// Draw a measured top-down plan with room selection and numbered door or stair transitions.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal partial class BuildingPlanDrawing : Control
    {
        internal event Action<KitVisitorPlan.Room> Chosen;
        private KitVisitorPlan _plan;
        private KitVisitorPlan.Room _selected;
        private List<(KitVisitorPlan.Room From,KitVisitorPlan.Link Step)> _route;
        private int _level;
        private Rect2 _bounds;
        private float ScaleM => Mathf.Max(.01f,Mathf.Min((Size.X-44)/_bounds.Size.X,(Size.Y-44)/_bounds.Size.Y));
        private Vector2 Screen(Vector2 p) => (p-_bounds.GetCenter())*ScaleM+Size/2;

        internal void ShowFloor(KitVisitorPlan plan, int level, KitVisitorPlan.Room selected,
            List<(KitVisitorPlan.Room From,KitVisitorPlan.Link Step)> route)
        {
            _plan = plan; _level = level; _selected = selected; _route = route;
            bool first = true;
            foreach (var room in plan.Rooms.Values)
            {
                if (room.Level != level) continue;
                foreach (var r in room.Source.Rects)
                {
                    var cell = new Rect2(r[0],r[1],r[2]-r[0],r[3]-r[1]);
                    _bounds = first ? cell : _bounds.Merge(cell);
                    first = false;
                }
            }
            if (first || !_bounds.HasArea()) _bounds = new Rect2(-1,-1,2,2);
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent ev)
        {
            if (ev is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click || _plan == null) return;
            var room = _plan.At(_level,(click.Position-Size/2)/ScaleM+_bounds.GetCenter());
            if (room != null) Chosen?.Invoke(room);
            AcceptEvent();
        }

        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero,Size), new Color("#111b20"));
            if (_plan == null) return;
            foreach (var room in _plan.Rooms.Values) if (room.Level == _level) DrawRoom(room);
            foreach (var room in _plan.Rooms.Values) if (room.Level == _level) DrawOpenings(room);
            if (_route == null) return;
            for (int i=0; i<_route.Count; i++)
                if (_route[i].From.Level == _level) Mark(Screen(_route[i].Step.At),i+1);
        }

        private void DrawRoom(KitVisitorPlan.Room room)
        {
            var fill = room == _selected ? new Color("#426d73") : room.Source.Role switch
            {
                "Stairwell" => new Color("#655942"),
                "Hallway" or "Entry" or "Corridor" or "Concourse" => new Color("#35444a"),
                _ => new Color("#25353b")
            };
            Rect2 largest = default;
            foreach (var r in room.Source.Rects)
            {
                var rect = new Rect2(Screen(new(r[0],r[1])),new Vector2(r[2]-r[0],r[3]-r[1])*ScaleM);
                DrawRect(rect,fill); DrawRect(rect,new Color("#9aa9aa"),false,1);
                if (rect.Area > largest.Area) largest = rect;
            }
            var font = ThemeDB.FallbackFont;
            if (largest.Size.Y >= 20 && font.GetStringSize(room.Label,fontSize:13).X < largest.Size.X-10)
                DrawString(font,largest.Position+new Vector2(0,largest.Size.Y*.5f+4),room.Label,
                    HorizontalAlignment.Center,largest.Size.X,13,new Color("#e2e8e5"));
        }

        private void DrawOpenings(KitVisitorPlan.Room room)
        {
            foreach (var link in room.Links)
            {
                var p=Screen(link.At);
                if (link.Kind == "stairs") DrawRect(new Rect2(p-new Vector2(3,3),new Vector2(6,6)),new Color("#dbc391"));
                else DrawCircle(p,2,new Color("#c7d3d1"));
            }
        }

        private void Mark(Vector2 pos, int step)
        {
            DrawCircle(pos,10,new Color("#f0c871"));
            DrawString(ThemeDB.FallbackFont,pos+new Vector2(-10,4),step.ToString(),HorizontalAlignment.Center,20,12,new Color("#1b2222"));
        }
    }
}
