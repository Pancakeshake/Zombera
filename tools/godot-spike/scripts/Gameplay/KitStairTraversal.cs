// Walk the authored flight between its landings, then keep the actor on that storey's actual slab.
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class KitStairTraversal
    {
        private KitGroundFloor _kit;
        private KitStairPaths _paths;
        private KitStairLanding _turn;
        private int _support;
        private Transform3D _world, _inverse;
        private KitStair _flight;
        private KitUpperFloor _deck;
        private float[] _supportRect;
        internal int Level { get; private set; }
        internal bool OnFlight => _flight != null;

        internal void Bind(KitGroundFloor kit, Transform3D world)
        {
            _kit = kit;
            _paths = kit?.Stairs is { Length: > 0 } ? KitStairPaths.For(kit) : null;
            _world = world;
            _inverse = world.AffineInverse();
            SetDeck(0);
        }

        private Vector2 Local(Vector2 p)
        {
            var v = _inverse * new Vector3(p.X, _world.Origin.Y, p.Y);
            return new(v.X, v.Z);
        }

        internal bool Move(Vector2 before, Vector2 after)
        {
            if (_paths == null) return true;
            var prev = Local(before);
            var next = Local(after);
            if (_flight == null) _flight = EnterFlight(prev, next);
            if (_flight != null) return StepFlight(prev, next);
            if (_turn != null) return Contains(_turn.Rect, next);
            return _deck == null || OnDeck(_deck, next);
        }

        private KitStair EnterFlight(Vector2 prev, Vector2 next)
        {
            foreach (var s in _paths.Runs)
            {
                if (s.FromLevel != _support && s.ToLevel != _support) continue;
                if (!Contains(s.Rect, next)) continue;
                float a = Progress(s, prev), b = Progress(s, next);
                bool uphill = s.FromLevel == _support && a <= 0.06f && b > a;
                bool downhill = s.ToLevel == _support && a >= 0.94f && b < a;
                if (uphill && AtEnd(prev,s.BottomLanding,s.Rect) || downhill && AtEnd(prev,s.TopLanding,s.Rect))
                    return s;
            }
            return null;
        }

        private bool StepFlight(Vector2 prev, Vector2 next)
        {
            var s = _flight;
            float t = Progress(s, next);
            if (Contains(s.Rect, next))
            {
                if (t >= 1f) SetDeck(s.ToLevel);
                else if (t <= 0f) SetDeck(s.FromLevel);
                return true;
            }
            float before = Progress(s, prev);
            if ((t >= 1f || before >= 0.93f) && Contains(s.TopLanding, next))
            { SetDeck(s.ToLevel); return true; }
            if ((t <= 0f || before <= 0.07f) && Contains(s.BottomLanding, next))
            { SetDeck(s.FromLevel); return true; }
            return false;
        }

        private void SetDeck(int level)
        {
            _support = level;
            _supportRect = null;
            if (level >= 0) Level = level;
            _flight = null;
            _turn = level < 0 ? _paths.Turns[-level - 1] : null;
            _deck = level > 0 ? _kit?.GetUpperFloor(level) : null;
        }

        internal bool TryHeight(Vector2 worldXZ, out float height)
        {
            height = 0;
            if (_paths == null) return false;
            var p = Local(worldXZ);
            float localY;
            if (_flight != null)
            {
                // Foot probes can straddle the first or last tread.
                if (!Contains(_flight.Rect, p, 0.35f)) return false;
                localY = Mathf.Lerp(_flight.Bottom[1], _flight.Top[1], Mathf.Clamp(Progress(_flight, p), 0f, 1f));
            }
            else if (_turn != null)
            {
                if (!Contains(_turn.Rect, p, 0.25f)) return false;
                localY = _turn.Y;
            }
            else if (_deck != null)
            {
                if (!OnDeck(_deck, p)) return false;
                localY = _deck.BaseY;
            }
            else
            {
                if (!OnGround(p)) return false;
                localY = _kit.GroundY;
            }
            height = _world.Origin.Y + _world.Basis.Y.Y * localY;
            return true;
        }

        private bool OnGround(Vector2 point)
        {
            if (Contains(_supportRect, point)) return true;
            if (_kit.Rooms == null) return false;
            foreach (var room in _kit.Rooms)
            {
                if (FindSupport(room.Rects, point)) return true;
            }
            return false;
        }

        private bool OnDeck(KitUpperFloor deck, Vector2 p) => Contains(_supportRect, p) || FindSupport(deck.FloorRects, p);

        private bool FindSupport(float[][] rects, Vector2 point)
        {
            if (rects == null) return false;
            foreach (var rect in rects)
            {
                if (!Contains(rect, point)) continue;
                _supportRect = rect;
                return true;
            }
            return false;
        }

        private static bool AtEnd(Vector2 p, float[] landing, float[] run) =>
            Contains(landing, p) || Contains(run, p);

        private static bool Contains(float[] r, Vector2 p, float epsilon = 0.003f) => r is { Length: 4 } &&
            p.X >= r[0] - epsilon && p.Y >= r[1] - epsilon && p.X <= r[2] + epsilon && p.Y <= r[3] + epsilon;

        private static float Progress(KitStair stair, Vector2 p)
        {
            var a = new Vector2(stair.Bottom[0], stair.Bottom[2]);
            var run = new Vector2(stair.Top[0], stair.Top[2]) - a;
            return (p - a).Dot(run) / run.LengthSquared();
        }
    }
}
