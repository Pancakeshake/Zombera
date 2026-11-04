// L4 order state machine (PLAN §3.1): select units -> op -> place/size/rotate the brush -> confirm ->
// one posted job. Unity-free so the transitions, every refusal, cancel and the real JobBoard round trip
// are proven offline. The live inputs arrive through LandscapeHandlerContext and ILandscapeJobPostPort.
using System;
using System.Collections.Generic;

namespace Zombera.Landscaping
{
    public enum LandscapeOrderState
    {
        Idle,
        OpChosen,
        Placing,
        Confirm,
        Posted,
    }

    public sealed class LandscapeOrderController
    {
        private sealed class ProtectionSet : IStructureProtectionSource
        {
            private readonly LandscapeHandlerContext _context;

            public ProtectionSet(LandscapeHandlerContext context)
            {
                _context = context;
            }

            /// <summary>True when the aggregate contains a live structure source (not roads/water).</summary>
            public bool IsAvailable
            {
                get
                {
                    IProtectionSource[] sources = _context.Protection;
                    if (sources == null)
                    {
                        return false;
                    }

                    for (int i = 0; i < sources.Length; i++)
                    {
                        if (sources[i] is IStructureProtectionSource structure && structure.IsAvailable)
                        {
                            return true;
                        }
                    }

                    return false;
                }
            }

            public void Stamp(ProtectionMask mask, HeightPatch rect)
            {
                IProtectionSource[] sources = _context.Protection;
                if (sources == null)
                {
                    return;
                }

                for (int i = 0; i < sources.Length; i++)
                {
                    sources[i]?.Stamp(mask, rect);
                }
            }
        }

        private readonly LandscapeHandlerContext _context;
        private readonly ILandscapeJobPostPort _poster;
        private readonly Func<float> _rain01;
        private readonly IProtectionSource _protection;
        private readonly List<long> _selected = new();
        private CrewMember[] _crew = Array.Empty<CrewMember>();

        private LandscapeOrderState _state;
        private LandscapeOp _op;
        private OpParams _params;
        private long _ownerId;
        private BrushShape _brush;
        private LandscapeLimits _limits;
        private LandscapeJob _previewJob;
        private JobTimeEstimate _estimate;
        private LandscapeRefusal _refusal;
        private string _refusalText;
        private bool _postFailed;
        private string _postMessage;
        private long _postedJobId;
        private LandscapeJob _postedJob;

        public LandscapeOrderController(LandscapeHandlerContext context, ILandscapeJobPostPort poster,
                                        Func<float> rain01 = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            if (context.Surfaces == null)
            {
                throw new ArgumentException("The order context needs a terrain surface source.", nameof(context));
            }

            _poster = poster ?? throw new ArgumentNullException(nameof(poster));
            _rain01 = rain01;
            _protection = new ProtectionSet(context);
        }

        public LandscapeOrderState State => _state;

        public LandscapeOp Op => _op;

        public OpParams Params => _params;

        /// <summary>The current brush; the lattice-snapped one while confirming.</summary>
        public BrushShape Brush => _brush;

        public long BrushOpId => _ownerId;

        /// <summary>Last validation refusal; None when the current brush is acceptable.</summary>
        public LandscapeRefusal Refusal => _refusal;

        /// <summary>The distinct, UI-showable reason for <see cref="Refusal"/> (empty when None).</summary>
        public string RefusalText => _refusalText;

        public bool PostFailed => _postFailed;

        public string PostMessage => _postMessage;

        public long PostedJobId => _postedJobId;

        public LandscapeJob PostedJob => _postedJob;

        /// <summary>The planned job while on the confirm step (also after a successful post).</summary>
        public LandscapeJob PreviewJob => _previewJob;

        public IReadOnlyList<long> SelectedWorkers => _selected;

        public int SetSelectedWorkers(IReadOnlyList<long> workerIds)
        {
            _selected.Clear();
            if (workerIds != null)
            {
                for (int i = 0; i < workerIds.Count; i++)
                {
                    long id = workerIds[i];
                    if (id != 0L && !_selected.Contains(id))
                    {
                        _selected.Add(id);
                    }
                }
            }

            if (_state == LandscapeOrderState.Confirm && _previewJob != null)
            {
                _estimate = BuildEstimate(_previewJob);
            }

            return _selected.Count;
        }

        /// <summary>Idle/OpChosen -> OpChosen. A different op may be chosen before placing.</summary>
        public bool SelectOp(LandscapeOp op, in OpParams parameters, long brushOpId)
        {
            if (_state != LandscapeOrderState.Idle && _state != LandscapeOrderState.OpChosen)
            {
                return false;
            }

            if (brushOpId == 0L)
            {
                return false;
            }

            _op = op;
            _params = parameters;
            _ownerId = brushOpId;
            _brush = null;
            _previewJob = null;
            _estimate = default;
            ClearRefusal();
            _state = LandscapeOrderState.OpChosen;
            return true;
        }

        /// <summary>OpChosen -> Placing. Circle or rect is carried by the brush itself.</summary>
        public bool Place(BrushShape brush)
        {
            if (_state != LandscapeOrderState.OpChosen || brush == null)
            {
                return false;
            }

            _brush = brush;
            ClearRefusal();
            _state = LandscapeOrderState.Placing;
            return true;
        }

        /// <summary>Placing: move / resize / rotate / flip circle<->rect, one immutable brush at a time.</summary>
        public bool UpdateBrush(BrushShape brush)
        {
            if (_state != LandscapeOrderState.Placing || brush == null)
            {
                return false;
            }

            _brush = brush;
            ClearRefusal();
            return true;
        }

        public bool MoveBrush(float centreX, float centreZ)
        {
            if (_state != LandscapeOrderState.Placing || _brush == null)
            {
                return false;
            }

            return UpdateBrush(_brush.Kind == BrushKind.Circle
                ? BrushShape.Circle(centreX, centreZ, _brush.Radius, _brush.FalloffMeters)
                : BrushShape.Rect(centreX, centreZ, _brush.Width, _brush.Height, _brush.YawDegrees,
                                  _brush.FalloffMeters));
        }

        /// <summary>Circle: the first value is the diameter. Rect: width then height.</summary>
        public bool ResizeBrush(float widthOrDiameter, float height)
        {
            if (_state != LandscapeOrderState.Placing || _brush == null)
            {
                return false;
            }

            if (widthOrDiameter <= 0f || height <= 0f)
            {
                return false;
            }

            return UpdateBrush(_brush.Kind == BrushKind.Circle
                ? BrushShape.Circle(_brush.CentreX, _brush.CentreZ, widthOrDiameter * 0.5f,
                                    _brush.FalloffMeters)
                : BrushShape.Rect(_brush.CentreX, _brush.CentreZ, widthOrDiameter, height,
                                  _brush.YawDegrees, _brush.FalloffMeters));
        }

        public bool RotateBrush(float yawDegrees)
        {
            if (_state != LandscapeOrderState.Placing || _brush == null ||
                _brush.Kind != BrushKind.Rect)
            {
                return false;
            }

            return UpdateBrush(BrushShape.Rect(_brush.CentreX, _brush.CentreZ, _brush.Width,
                                               _brush.Height, yawDegrees, _brush.FalloffMeters));
        }

        public bool SetBrushKind(BrushKind kind)
        {
            if (_state != LandscapeOrderState.Placing || _brush == null)
            {
                return false;
            }

            if (_brush.Kind == kind)
            {
                return true;
            }

            if (kind == BrushKind.Circle)
            {
                float radius = Math.Max(_brush.Width, _brush.Height) * 0.5f;
                return UpdateBrush(BrushShape.Circle(_brush.CentreX, _brush.CentreZ, radius,
                                                     _brush.FalloffMeters));
            }

            float side = _brush.Radius * 2f;
            return UpdateBrush(BrushShape.Rect(_brush.CentreX, _brush.CentreZ, side, side,
                                               _brush.YawDegrees, _brush.FalloffMeters));
        }

        /// <summary>Op change on the confirm step keeps the brush and drops back to Placing.</summary>
        public bool ChangeOp(LandscapeOp op, in OpParams parameters)
        {
            if (_state != LandscapeOrderState.OpChosen && _state != LandscapeOrderState.Placing &&
                _state != LandscapeOrderState.Confirm)
            {
                return false;
            }

            _op = op;
            _params = parameters;
            _previewJob = null;
            _estimate = default;
            ClearRefusal();
            if (_state == LandscapeOrderState.Confirm)
            {
                _state = LandscapeOrderState.Placing;
            }

            return true;
        }

        /// <summary>
        ///     Placing -> Confirm. Validates exactly §3.1 step 2 (volume, brush side, at least one unprotected
        ///     sample) through the shared L2 validator, then plans the job and its live time estimate.
        /// </summary>
        public bool RequestConfirm()
        {
            if (_state != LandscapeOrderState.Placing || _brush == null)
            {
                return false;
            }

            LandscapeValidation validation;
            try
            {
                validation = LandscapeOrderValidator.Validate(BuildOrder(_brush), _context.Surfaces,
                                                              _protection, BestEased());
            }
            catch (InvalidOperationException)
            {
                SetRefusal(LandscapeRefusal.NoTerrain);
                return false;
            }

            if (!validation.Accepted)
            {
                SetRefusal(validation.Refusal);
                return false;
            }

            _brush = validation.Brush;
            _limits = validation.Limits;
            try
            {
                _previewJob = LandscapeJob.Create(0L, BuildOrder(_brush), _limits, _context.Surfaces);
            }
            catch (InvalidOperationException)
            {
                SetRefusal(LandscapeRefusal.NoTerrain);
                _previewJob = null;
                return false;
            }

            _estimate = BuildEstimate(_previewJob);
            ClearRefusal();
            _state = LandscapeOrderState.Confirm;
            return true;
        }

        /// <summary>Confirm -> Posted. Posts ONE job and registers its handler; a failed port stays on Confirm.</summary>
        public bool Confirm()
        {
            if (_state != LandscapeOrderState.Confirm || _previewJob == null)
            {
                return false;
            }

            // The registry can disappear between RequestConfirm and Confirm: recheck the gate here.
            if (!HasStructureProtection())
            {
                _postFailed = false;
                _postMessage = null;
                SetRefusal(LandscapeRefusal.ProtectionUnavailable);
                return false;
            }

            ClearRefusal();
            var handler = new LandscapeWorkHandler(_previewJob, _context);
            if (!_poster.TryPost(BuildRequest(_previewJob), handler, out long boardJobId) ||
                boardJobId == 0L)
            {
                _postFailed = true;
                _postMessage = "The job board is not ready; the order stays on the confirm step.";
                return false;
            }

            _postedJobId = boardJobId;
            _postedJob = _previewJob;
            _postFailed = false;
            _postMessage = null;
            ClearRefusal();
            _state = LandscapeOrderState.Posted;
            return true;
        }

        /// <summary>Any state -> Idle. Never posts anything. A job already posted on the board is not cancelled here.</summary>
        public bool Cancel()
        {
            bool wasActive = _state != LandscapeOrderState.Idle;
            _state = LandscapeOrderState.Idle;
            _brush = null;
            _previewJob = null;
            _estimate = default;
            _limits = default;
            _postFailed = false;
            _postMessage = null;
            ClearRefusal();
            return wasActive;
        }

        public bool TryGetEstimate(out JobTimeEstimate estimate)
        {
            estimate = _estimate;
            return _previewJob != null;
        }

        private LandscapeOrder BuildOrder(BrushShape brush)
        {
            return new LandscapeOrder(TileOf(brush.CentreX), TileOf(brush.CentreZ), _op, brush, _params);
        }

        private static int TileOf(float metres)
        {
            return (int)Math.Floor(metres / LandscapeConstants.TileSizeMeters);
        }

        private float BestEased()
        {
            float best = 0f;
            if (_context.Skill == null)
            {
                return best;
            }

            for (int i = 0; i < _selected.Count; i++)
            {
                float eased = _context.Skill.Eased01(_selected[i]);
                if (eased > best)
                {
                    best = eased;
                }
            }

            return best > 1f ? 1f : best;
        }

        private JobTimeEstimate BuildEstimate(LandscapeJob job)
        {
            CrewMember[] crew = BuildCrew();
            float rain = _rain01 != null ? _rain01() : 0f;
            return JobTimeEstimator.Estimate(job.NominalCutM3, job.NominalFillM3, job.Op,
                                             job.RequiresBreakTool ? 1f : 0f, crew, rain);
        }

        private CrewMember[] BuildCrew()
        {
            if (_crew.Length != _selected.Count)
            {
                _crew = new CrewMember[_selected.Count];
            }

            for (int i = 0; i < _selected.Count; i++)
            {
                long workerId = _selected[i];
                ToolInfo tool = _context.Tools != null ? _context.Tools.Get(workerId) : ToolInfo.Hands;
                float eased = _context.Skill != null ? _context.Skill.Eased01(workerId) : 0f;
                _crew[i] = new CrewMember(eased, WorkRates.ToolMultiplier(tool.DigTier),
                                          WorkRates.QualityMultiplier(tool.Quality));
            }

            return _crew;
        }

        private LandscapeJobPostRequest BuildRequest(LandscapeJob job)
        {
            BrushShape brush = job.Brush;
            bool rect = brush.Kind == BrushKind.Rect;
            return new LandscapeJobPostRequest
            {
                TypeId = "landscape",
                ColumnId = "landscape",
                SkillKey = "landscaping",
                PositionX = brush.CentreX,
                PositionZ = brush.CentreZ,
                Radius = rect ? 0f : brush.Radius,
                RectWidth = rect ? brush.Width : 0f,
                RectHeight = rect ? brush.Height : 0f,
                WorkAmountGameMinutes = job.WorkAmountGameMinutes,
                MaxWorkers = job.Plan.MaxWorkers,
                OwnerKind = LandscapeJobPostRequest.BrushOpOwnerKind,
                OwnerId = _ownerId,
            };
        }

        private bool HasStructureProtection() =>
            _protection is IStructureProtectionSource structure && structure.IsAvailable;

        private void SetRefusal(LandscapeRefusal refusal)
        {
            _refusal = refusal;
            _refusalText = LandscapeOrderRefusalText.Describe(refusal);
        }

        private void ClearRefusal()
        {
            _refusal = LandscapeRefusal.None;
            _refusalText = string.Empty;
        }
    }
}
