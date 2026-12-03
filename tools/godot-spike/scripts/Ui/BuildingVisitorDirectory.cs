// A building-local floor directory and marked evacuation plan for the currently open cutaway.
using Godot;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.GodotSpike
{
    internal partial class BuildingVisitorDirectory : CanvasLayer
    {
        private OptionButton _floors;
        private ItemList _rooms;
        private Label _heading, _selection, _instructions;
        private Button _escape, _setStart, _directions, _follow, _stop;
        private LineEdit _search;
        private KitVisitorPlan.Room _start, _occupied;
        private bool _toRoom;
        internal event System.Action<KitVisitorPlan,KitVisitorPlan.Room> FollowRequested;
        internal event System.Action StopRequested;
        internal IReadOnlyList<KitVisitorPlan.Room> SearchResults => _listed;
        private BuildingPlanDrawing _drawing;
        private readonly List<KitVisitorPlan.Room> _listed = new();
        private List<(KitVisitorPlan.Room From,KitVisitorPlan.Link Step)> _route;
        private KitVisitorPlan _plan;
        private KitVisitorPlan.Room _selected;
        private int _level;
        private Input.MouseModeEnum _previousMouse;
        internal int Building { get; private set; } = -1;
        internal int ViewedLevel => _level;
        internal int RouteLength => _route?.Count ?? 0;
        internal KitVisitorPlan.Room SelectedRoom => _selected;

        public override void _Ready()
        {
            Layer = 18;
            Visible = false;
            var shade = new ColorRect { Color = new Color(0,0,0,.58f), MouseFilter = Control.MouseFilterEnum.Stop };
            AddChild(shade); shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var panel = new PanelContainer();
            shade.AddChild(panel);
            panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            panel.AnchorLeft = .09f; panel.AnchorRight = .91f; panel.AnchorTop = .10f; panel.AnchorBottom = .90f;
            var style = new StyleBoxFlat { BgColor=GodotCrimsonTheme.PanelDeep, ContentMarginLeft=20,ContentMarginRight=20,
                ContentMarginTop=16,ContentMarginBottom=16 };
            panel.AddThemeStyleboxOverride("panel",style);
            var page = new VBoxContainer();
            page.AddThemeConstantOverride("separation",12); panel.AddChild(page);
            var header = new HBoxContainer(); page.AddChild(header);
            _heading = GodotCrimsonTheme.MakeLabel("",24,GodotCrimsonTheme.Bone);
            _heading.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill; header.AddChild(_heading);
            _floors = new OptionButton { TooltipText="Choose a floor to view" }; header.AddChild(_floors);
            _floors.ItemSelected += index => ViewLevel(_floors.GetItemId((int)index));
            var close = GodotCrimsonTheme.MakeCompactButton("Close"); header.AddChild(close); close.Pressed += Close;
            var body = new HBoxContainer { SizeFlagsVertical=Control.SizeFlags.ExpandFill };
            body.AddThemeConstantOverride("separation",16); page.AddChild(body);
            _drawing = new BuildingPlanDrawing { SizeFlagsHorizontal=Control.SizeFlags.ExpandFill, MouseFilter=Control.MouseFilterEnum.Stop };
            _drawing.Chosen += SelectRoom; body.AddChild(_drawing);
            _drawing.Resized += _drawing.QueueRedraw;
            var side = new VBoxContainer { CustomMinimumSize=new(190,0), SizeFlagsHorizontal=Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio=.43f };
            body.AddChild(side);
            _search=new LineEdit {PlaceholderText="Find a room on any floor", ClearButtonEnabled=true};
            side.AddChild(_search);
            _search.TextChanged += _ => RefreshListings();
            _rooms = new ItemList { SizeFlagsVertical=Control.SizeFlags.ExpandFill }; side.AddChild(_rooms);
            _rooms.ItemSelected += index => SelectRoom(_listed[(int)index]);
            _selection = GodotCrimsonTheme.MakeLabel("",15,GodotCrimsonTheme.Bone); side.AddChild(_selection);
            var row=new HBoxContainer(); side.AddChild(row);
            _setStart=ActionButton(row,"Set start",SetStart);
            _directions=ActionButton(row,"Route here",TraceToSelected);
            _escape=ActionButton(side,"Trace route to an exit",TraceExit);
            _follow=ActionButton(side,"Guide me here",FollowSelected);
            _stop=ActionButton(side,"End active guidance",()=>{ StopRequested?.Invoke(); _stop.Visible=false; });
            var scroll = new ScrollContainer { SizeFlagsVertical=Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio=.8f,
                HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled };
            side.AddChild(scroll);
            _instructions=GodotCrimsonTheme.MakeLabel("",14,GodotCrimsonTheme.Muted);
            _instructions.AutowrapMode=TextServer.AutowrapMode.WordSmart;
            _instructions.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill; scroll.AddChild(_instructions);
        }

        private static Button ActionButton(Container parent,string label,System.Action action)
        {
            var button=GodotCrimsonTheme.MakeCompactButton(label);
            parent.AddChild(button); button.Pressed += action;
            return button;
        }

        internal void Open(int building, KitVisitorPlan plan, int level, KitVisitorPlan.Room start,bool guiding=false)
        {
            Building=building; _plan=plan; _selected=start; _occupied=start; _start=start; _route=null; _toRoom=false;
            _search.Text=""; _stop.Visible=guiding;
            _previousMouse=Input.MouseMode; Input.MouseMode=Input.MouseModeEnum.Visible;
            _heading.Text=CultureInfo.InvariantCulture.TextInfo.ToTitleCase((plan.Kit ?? "Building").Replace('-',' '))+"  /  Floor plan";
            _floors.Clear();
            foreach (var key in plan.Floors.Keys) _floors.AddItem(KitVisitorPlan.LevelName(key),key);
            ViewLevel(plan.Floors.ContainsKey(level)?level:0);
            Visible=true;
            _floors.GrabFocus();
        }

        internal void ViewLevel(int level)
        {
            if (!_plan.Floors.ContainsKey(level)) return;
            _level=level; _floors.Select(_floors.GetItemIndex(level));
            RefreshListings();
        }

        internal void Search(string text)
        {
            _search.Text=text;
            RefreshListings();
        }

        private void RefreshListings()
        {
            if (_plan==null) return;
            _rooms.Clear(); _listed.Clear();
            string query=_search.Text.Trim();
            bool Matches(string label) => label?.Contains(query,System.StringComparison.OrdinalIgnoreCase)==true;
            foreach (var room in _plan.Rooms.Values)
            {
                bool include=query.Length==0 ? room.Level==_level : Matches(room.Label)||Matches(room.Source.Role);
                if (include) _listed.Add(room);
            }
            _listed.Sort((a,b)=>a.Level!=b.Level ? a.Level.CompareTo(b.Level) : string.CompareOrdinal(a.Label,b.Label));
            foreach (var room in _listed)
                _rooms.AddItem(query.Length==0 ? room.Label : $"{KitVisitorPlan.LevelName(room.Level)} · {room.Label}");
            RefreshSelection();
        }

        internal void SelectRoom(KitVisitorPlan.Room room)
        {
            if (_selected!=room) { _route=null; _toRoom=false; }
            _selected=room;
            if (room!=null && _level!=room.Level) ViewLevel(room.Level);
            else RefreshSelection();
        }

        internal void SetStart()
        {
            _start=_selected; _route=null; _toRoom=false;
            RefreshSelection();
        }

        internal void TraceToSelected()
        {
            _toRoom=true; _route=KitVisitorPlan.Between(_start,_selected);
            RefreshSelection();
        }

        internal void FollowSelected()
        {
            if (_occupied==null || _selected==null || _occupied==_selected) return;
            FollowRequested?.Invoke(_plan,_selected);
        }

        internal void TraceExit()
        {
            _toRoom=false; _route=KitVisitorPlan.Route(_selected);
            RefreshSelection();
        }

        private void RefreshSelection()
        {
            int index=_listed.IndexOf(_selected);
            if (index>=0) _rooms.Select(index); else _rooms.DeselectAll();
            _selection.Text=_listed.Count==0 ? "No matching rooms" : _selected?.Label ?? "Choose a room";
            _setStart.Disabled=_selected==null;
            _directions.Disabled=_selected==null || _start==null;
            _follow.Visible=_occupied!=null;
            _follow.Disabled=_selected==null || _selected==_occupied;
            _escape.Disabled=_selected==null;
            _instructions.Text=DescribeRoute();
            _drawing.ShowFloor(_plan,_level,_selected,_route);
        }

        private string DescribeRoute()
        {
            string origin=_start==null ? "Select a starting room." : $"From {_start.Label} · {KitVisitorPlan.LevelName(_start.Level)}";
            if (_route==null) return origin;
            if (_toRoom && _route.Count==0) return _start==_selected ? "Start and destination are the same room." : "No connected indoor route.";

            if (_route.Count == 0) return "No mapped pedestrian exit from this room.";
            var text=new System.Text.StringBuilder();
            if (_toRoom) text.AppendLine(origin);
            for (int i=0; i<_route.Count; i++)
            {
                var (from,step)=_route[i];
                if (i == 0 || from.Level != _route[i-1].From.Level) text.AppendLine(KitVisitorPlan.LevelName(from.Level));
                text.Append(i+1).Append(". ");
                if (step.To == null) text.AppendLine(step.Kind=="open exit" ? "Open archway to the exterior" : "Exterior door");
                else if (step.Kind=="stairs") text.Append("Stairs to ").AppendLine(KitVisitorPlan.LevelName(step.To.Level));
                else text.AppendLine(step.To.Label);
            }
            return text.ToString().TrimEnd();
        }

        internal void Close()
        {
            if (!Visible) return;
            Visible=false; Input.MouseMode=_previousMouse;
            Building=-1; _plan=null; _selected=null; _occupied=null; _start=null; _route=null; _listed.Clear();
        }
    }
}
