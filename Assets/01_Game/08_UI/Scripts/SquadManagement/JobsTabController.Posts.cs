// Jobs tab "Posts & patrols" section: the two authoring buttons and a scrollable list of the registry's
// posts/routes (name, radius or waypoint count, assigned member names, one Remove per row). The list is
// rebuilt only when StandingPostRegistry.Changed fires, never per frame.
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters.Work;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;
using Zombera.Jobs.Presentation;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class JobsTabController
    {
        private const float PostRowHeight = 26f;
        private const float PostNameWidth = 74f;

        private readonly StringBuilder _postLabel = new(96);

        private RectTransform _postsListContent;
        private GroundClickAuthoringMode _authoringMode;

        private void BuildPostsPanel()
        {
            _postsRoot = JobsTabUIPrimitives.CreateRect("PostsAndPatrols", _shell);
            PlaceInShell(_postsRoot, _grid.PostsPanel);
            MakePanel(_postsRoot, PanelMid);

            var title = MakeText(_postsRoot, "PostsTitle", "POSTS & PATROLS", 13f, TextPrimary, FontStyles.Bold,
                TextAlignmentOptions.MidlineLeft);
            PlaceInShell(title.rectTransform, _grid.PostsTitle);

            _postsListContent = BuildPostsList();

            var addRoot = CreatePlaced("AddGuardPost", _postsRoot, _grid.AddGuardPost);
            MakeClickable(addRoot, new Color(0.24f, 0.36f, 0.22f, 1f), BeginGuardAuthoring);
            AddButtonLabel(addRoot, "ADD GUARD POST", 10f);

            var patrolRoot = CreatePlaced("DrawPatrol", _postsRoot, _grid.DrawPatrol);
            MakeClickable(patrolRoot, new Color(0.24f, 0.36f, 0.22f, 1f), BeginPatrolAuthoring);
            AddButtonLabel(patrolRoot, "DRAW PATROL", 10f);

            BindPostRegistry();
            RebuildPostsList();
        }

        // The right half of the existing posts panel; the left keeps the title and the two buttons.
        private RectTransform BuildPostsList()
        {
            var panel = _grid.PostsPanel;
            var area = new LayoutRect(panel.X + 420f, panel.Y + 24f, panel.W - 432f, panel.H - 32f);
            var listRoot = JobsTabUIPrimitives.CreateRect("PostsList", _postsRoot);
            PlaceInShell(listRoot, area);
            JobsTabUIPrimitives.BuildVerticalScroll(listRoot, Vector2.zero, Vector2.zero, out var content);
            return content;
        }

        private void BeginGuardAuthoring()
        {
            var mode = EnsureAuthoringMode();
            if (mode != null)
            {
                mode.Begin(PostAuthoringMode.PlacingGuard);
            }
        }

        private void BeginPatrolAuthoring()
        {
            var mode = EnsureAuthoringMode();
            if (mode != null)
            {
                mode.Begin(PostAuthoringMode.DrawingPatrol);
            }
        }

        // Added once to the HUD canvas, not to this panel: the panel is disabled while authoring runs.
        private GroundClickAuthoringMode EnsureAuthoringMode()
        {
            if (_authoringMode != null)
            {
                _authoringMode.Bind(_workManager, RefreshFromRuntime);
                return _authoringMode;
            }

            var canvas = _hostRoot != null ? _hostRoot.GetComponentInParent<Canvas>() : null;
            var host = canvas != null ? canvas.transform.root : (_hostRoot != null ? _hostRoot.root : transform);
            _authoringMode = host.GetComponentInChildren<GroundClickAuthoringMode>(true);
            if (_authoringMode == null)
            {
                _authoringMode = host.gameObject.AddComponent<GroundClickAuthoringMode>();
                Debug.Log("[Jobs] Ground-click authoring mode added to '" + host.name + "'.");
            }

            _authoringMode.Bind(_workManager, RefreshFromRuntime);
            return _authoringMode;
        }

        private void BindPostRegistry()
        {
            WorkManager.BoardReady -= OnBoardReady;
            WorkManager.BoardReady += OnBoardReady;

            var board = _workManager != null ? _workManager.Board : null;
            if (board == null)
            {
                return;
            }

            board.Posts.Changed -= OnPostsChanged;
            board.Posts.Changed += OnPostsChanged;
        }

        private void UnbindPostRegistry()
        {
            WorkManager.BoardReady -= OnBoardReady;
            var board = _workManager != null ? _workManager.Board : null;
            if (board != null)
            {
                board.Posts.Changed -= OnPostsChanged;
            }
        }

        private void OnBoardReady(JobBoard board)
        {
            if (board == null)
            {
                return;
            }

            if (_workManager == null)
            {
                _workManager = WorkManager.Instance;
            }

            board.Posts.Changed -= OnPostsChanged;
            board.Posts.Changed += OnPostsChanged;
            RebuildPostsList();
        }

        private void OnPostsChanged() => RebuildPostsList();

        private void RefreshPostsList() => RebuildPostsList();

        private void RebuildPostsList()
        {
            if (_postsListContent == null)
            {
                return;
            }

            JobsTabUIPrimitives.ClearChildren(_postsListContent);
            var board = _workManager != null ? _workManager.Board : null;
            if (board == null)
            {
                AddPostsEmptyRow("No job board yet.");
                return;
            }

            var posts = board.Posts;
            if (posts.PostCount == 0 && posts.RouteCount == 0)
            {
                AddPostsEmptyRow("No guard posts or patrols yet.");
                return;
            }

            for (var i = 0; i < posts.PostCount; i++)
            {
                AddGuardPostRow(posts, posts.PostAt(i));
            }

            for (var i = 0; i < posts.RouteCount; i++)
            {
                AddPatrolRouteRow(posts, posts.RouteAt(i));
            }
        }

        private void AddGuardPostRow(StandingPostRegistry posts, in GuardPost post)
        {
            var postId = post.Id;
            var jobId = posts.TryGetPostJob(postId, out var mapped) ? mapped : JobId.None;
            _postLabel.Clear();
            _postLabel.Append("Guard Post ").Append(postId);
            _postLabel.Append(" · r ").Append(post.Radius.ToString("0.#")).Append(" m · ");
            AppendAssigned(_postLabel, jobId);
            AddPostsRow(_postLabel.ToString(), () => RemoveGuardPost(postId));
        }

        private void AddPatrolRouteRow(StandingPostRegistry posts, PatrolRoute route)
        {
            if (route == null)
            {
                return;
            }

            var jobId = posts.TryGetRouteJob(route.Id, out var mapped) ? mapped : JobId.None;
            _postLabel.Clear();
            _postLabel.Append("Patrol ").Append(route.Id);
            _postLabel.Append(" · ").Append(route.WaypointCount).Append(" wp · ");
            AppendAssigned(_postLabel, jobId);
            AddPostsRow(_postLabel.ToString(), () => RemovePatrolRoute(route.Id));
        }

        private void AppendAssigned(StringBuilder builder, JobId jobId)
        {
            if (jobId.IsNone || _workManager == null)
            {
                builder.Append("unassigned");
                return;
            }

            _workManager.CopyRoster(_rosterScratch);
            var any = false;
            for (var i = 0; i < _rosterScratch.Count; i++)
            {
                var worker = _rosterScratch[i];
                if (!_workManager.TryGetWorkerClaim(worker.WorkerId, out var claim) || claim.Id != jobId)
                {
                    continue;
                }

                if (any)
                {
                    builder.Append(", ");
                }

                builder.Append(worker.Name);
                any = true;
            }

            if (!any)
            {
                builder.Append("unassigned");
            }
        }

        private void AddPostsEmptyRow(string text)
        {
            var row = CreatePostsRow();
            var label = MakeText(row, "Empty", text, 10f, TextMuted, FontStyles.Normal,
                TextAlignmentOptions.MidlineLeft);
            JobsTabUIPrimitives.Stretch(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f),
                new Vector2(-6f, 0f));
        }

        private void AddPostsRow(string label, System.Action onRemove)
        {
            var row = CreatePostsRow();
            var text = MakeText(row, "Label", label, 10f, TextPrimary, FontStyles.Normal,
                TextAlignmentOptions.MidlineLeft);
            JobsTabUIPrimitives.Stretch(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f),
                new Vector2(-PostNameWidth, 0f));

            var remove = JobsTabUIPrimitives.CreateRect("Remove", row);
            JobsTabUIPrimitives.Stretch(remove, new Vector2(1f, 0f), new Vector2(1f, 1f),
                new Vector2(-PostNameWidth + 4f, 2f), new Vector2(-4f, -2f));
            MakeClickable(remove, new Color(0.42f, 0.22f, 0.18f, 1f), onRemove);
            var removeLabel = MakeText(remove, "Label", "REMOVE", 9f, TextPrimary, FontStyles.Bold,
                TextAlignmentOptions.Center);
            JobsTabUIPrimitives.Stretch(removeLabel.rectTransform, Vector2.zero, Vector2.one, Vector2.zero,
                Vector2.zero);
        }

        private RectTransform CreatePostsRow()
        {
            var row = JobsTabUIPrimitives.CreateRect("PostRow", _postsListContent);
            var layout = row.gameObject.AddComponent<LayoutElement>();
            layout.minHeight = PostRowHeight;
            layout.preferredHeight = PostRowHeight;
            var background = JobsTabUIPrimitives.AddImage(row, RowBackgroundAlt, null);
            background.raycastTarget = false;
            return row;
        }

        private void RemoveGuardPost(long postId)
        {
            _workManager?.Board?.RemoveGuardPost(postId);
        }

        private void RemovePatrolRoute(long routeId)
        {
            _workManager?.Board?.RemovePatrolRoute(routeId);
        }
    }
}
