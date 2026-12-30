using System;
using System.Collections.Generic;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

/// <summary>
/// The frame that Settings, Dual Screen and Saves share: the page's name and its sections on the left, and the open
/// section on the right, straight on the backdrop. On a tall screen the sections become a row above it.
/// A page calls <see cref="Start"/> at the end of its constructor, and adds each section's contents in <see cref="Fill"/>.
/// </summary>
public abstract class SectionPage : LinearLayout
{
    protected const int MatchParent = ViewGroup.LayoutParams.MatchParent;
    protected const int WrapContent = ViewGroup.LayoutParams.WrapContent;

    protected readonly record struct Section(string Name, string About);

    private readonly List<TextView> _tabs = new();
    private Section[] _sections = Array.Empty<Section>();
    private View _back = null!, _holder = null!;
    private int _open;

    protected MainActivity Activity { get; }
    protected ValleyTheme Theme { get; }
    protected bool Wide { get; }

    /// <summary>Where <see cref="Fill"/> puts things.</summary>
    protected LinearLayout Body { get; private set; } = null!;

    /// <summary>The part that scrolls.</summary>
    public ScrollView Pane { get; private set; } = null!;

    /// <summary>Where the focus starts when the page opens.</summary>
    public string OpenSectionKey => TabKey(_open);

    protected SectionPage(MainActivity activity, ValleyTheme theme) : base(activity)
    {
        Activity = activity;
        Theme = theme;
        var metrics = activity.Resources?.DisplayMetrics;
        Wide = metrics == null || metrics.WidthPixels > metrics.HeightPixels;
        Orientation = Wide ? Orientation.Horizontal : Orientation.Vertical;
        Focusable = false;
        UiKit.DisableSystemFocusWash(this);
    }

    /// <summary>Adds the contents of a section to <see cref="Body"/>.</summary>
    protected abstract void Fill(int section);

    /// <summary>Called when another section opens, to remember it for the next visit.</summary>
    protected abstract void Remember(int section);

    protected int Dp(float dp) => UiKit.Dp(Activity, dp);

    private static string TabKey(int index) => $"page:section_{index}";

    // ==================== Frame ====================

    protected void Start(string title, Section[] sections, int open)
    {
        _sections = sections;
        _open = Math.Clamp(open, 0, sections.Length - 1);

        var side = new LinearLayout(Activity) { Orientation = Orientation.Vertical, Focusable = false };
        side.SetClipChildren(false);

        // Takes the focus while a section is swapped. Otherwise Android gives it to the first button it finds, which
        // is the back button, and that lights up for a moment.
        _holder = new View(Activity) { Focusable = true, FocusableInTouchMode = true };
        UiKit.DisableSystemFocusWash(_holder);
        side.AddView(_holder, new LayoutParams(1, 1));

        var top = new LinearLayout(Activity) { Orientation = Orientation.Horizontal, Focusable = false };
        top.SetGravity(GravityFlags.CenterVertical);
        top.SetClipChildren(false);
        _back = UiKit.IconChipButton(Activity, Theme, UiIconKind.Back, null, Activity.NavigateBackToHome, focusKey: "nav:back");
        _back.ContentDescription = "Back to home";
        top.AddView(_back);
        var name = UiKit.TitleText(Activity, Theme, title, 24f);
        name.SetPadding(Dp(14), 0, 0, 0);
        top.AddView(name);

        var tabs = new LinearLayout(Activity) { Orientation = Wide ? Orientation.Vertical : Orientation.Horizontal, Focusable = false };
        for (int i = 0; i < sections.Length; i++)
        {
            int index = i;
            var tab = UiKit.Tab(Activity, Theme, sections[i].Name, i == _open, () =>
            {
                Open(index);
                FocusTab(); // or the focus stays on the section that was open
            }, TabKey(i));
            _tabs.Add(tab);
            tabs.AddView(tab, new LayoutParams(Wide ? MatchParent : WrapContent, Dp(44)));
        }

        Pane = UiKit.ScrollContainer(Activity, Theme, out var body);
        Body = body;
        // Rows fade out at the edges instead of being cut off by nothing.
        Pane.VerticalFadingEdgeEnabled = true;
        Pane.SetFadingEdgeLength(Dp(28));

        if (Wide)
        {
            top.SetPadding(Dp(28), Dp(24), 0, Dp(18));
            side.AddView(top);
            var scroll = new ScrollView(Activity) { VerticalScrollBarEnabled = false, Focusable = false };
            tabs.SetPadding(Dp(24), 0, Dp(8), Dp(16));
            scroll.AddView(tabs);
            side.AddView(scroll, new LayoutParams(MatchParent, 0, 1f));
            AddView(side, new LayoutParams(Dp(232), MatchParent));
            body.SetPadding(Dp(12), Dp(24), Dp(32), Dp(40));
            AddView(Pane, new LayoutParams(0, MatchParent, 1f));
        }
        else
        {
            top.SetPadding(Dp(16), Dp(14), Dp(16), Dp(8));
            side.AddView(top);
            var scroll = new HorizontalScrollView(Activity) { HorizontalScrollBarEnabled = false, Focusable = false };
            tabs.SetPadding(Dp(8), 0, Dp(8), 0);
            scroll.AddView(tabs);
            side.AddView(scroll);
            AddView(side, new LayoutParams(MatchParent, WrapContent));
            body.SetPadding(Dp(8), Dp(14), Dp(8), Dp(40));
            AddView(Pane, new LayoutParams(MatchParent, 0, 1f));
        }
        FillBody();
        UiMotion.RiseIn(Body);
    }

    protected void Open(int index)
    {
        if (index == _open) return;
        bool forward = index > _open;
        _open = index;
        Remember(index);
        for (int i = 0; i < _tabs.Count; i++) UiKit.StyleTab(_tabs[i], Theme, i == index);

        if (IsInside(Pane, FindFocus())) _holder.RequestFocus();
        FillBody();
        UiMotion.JumpTo(Pane, 0);
        UiMotion.SwapContent(Body, forward, vertical: Wide);
    }

    private void FillBody()
    {
        Body.RemoveAllViews();
        var (name, about) = _sections[_open];
        var heading = UiKit.TitleText(Activity, Theme, name, 24f);
        heading.SetPadding(Dp(16), Dp(4), Dp(16), 0);
        Body.AddView(heading);
        var line = UiKit.BodyText(Activity, Theme, about, 13.5f);
        line.SetPadding(Dp(16), Dp(4), Dp(16), Dp(14));
        Body.AddView(line);
        Fill(_open);
    }

    // ==================== Controller ====================

    /// <summary>L1 and R1 go through the sections.</summary>
    public void HandleShoulder(bool right)
    {
        bool inPane = IsInside(Pane, FindFocus()) || FindFocus() == _holder;
        Open((_open + (right ? 1 : _sections.Length - 1)) % _sections.Length);
        if (inPane) UiMotion.BeforeNextFrame(Pane, FocusPane);
        else FocusTab();
    }

    /// <returns>False when the focused view should handle the press itself.</returns>
    public bool Move(FocusSearchDirection dir)
    {
        var current = FindFocus();
        if (current == null || current == _holder)
        {
            FocusTab();
            return true;
        }

        var (previous, next, toPane, toTabs) = Wide
            ? (FocusSearchDirection.Up, FocusSearchDirection.Down, FocusSearchDirection.Right, FocusSearchDirection.Left)
            : (FocusSearchDirection.Left, FocusSearchDirection.Right, FocusSearchDirection.Down, FocusSearchDirection.Up);

        if (current == _back)
        {
            if (dir is FocusSearchDirection.Down or FocusSearchDirection.Right) FocusTab();
            return true;
        }

        if (current is TextView tab && _tabs.Contains(tab))
        {
            if (dir == next && _open < _tabs.Count - 1) Open(_open + 1);
            else if (dir == previous && _open > 0) Open(_open - 1);
            else if (dir == toPane)
            {
                FocusPane();
                return true;
            }
            else if (dir == FocusSearchDirection.Up)
            {
                UiKit.FocusAndScrollIntoView(_back, null);
                return true;
            }
            FocusTab();
            return true;
        }

        // Going back to the list always lands on the open section, not on whichever one is closest.
        bool atTop = Pane.ScrollY == 0;
        if (!UiKit.MoveFocusSpatial(Pane, current, dir, Pane)) return false;
        if (FindFocus() != current) return true;
        if (dir == toTabs && (Wide || atTop)) FocusTab();
        // The heading can't be picked, so show it again when there is nothing left above.
        else if (dir == FocusSearchDirection.Up) UiMotion.GlideTo(Pane, 0);
        return true;
    }

    private void FocusTab() => UiKit.FocusAndScrollIntoView(_tabs[_open], null);

    private void FocusPane()
    {
        var views = new List<View>();
        UiKit.CollectFocusCandidates(Pane, views);
        if (views.Count > 0) UiKit.FocusAndScrollIntoView(views[0], Pane);
        else FocusTab();
    }

    private static bool IsInside(ViewGroup parent, View? view)
    {
        for (var p = view?.Parent; p != null; p = p.Parent)
            if (ReferenceEquals(p, parent) || p.Equals(parent)) return true;
        return false;
    }

    // ==================== Contents ====================

    /// <summary>Rows that belong together, under a small title. Without a title they follow the heading directly.</summary>
    protected void Group(string? title, params View?[] rows)
    {
        if (title != null) Body.AddView(SettingRows.GroupTitle(Activity, Theme, title, first: Body.ChildCount <= 2));
        SettingRows.AddRows(Body, Theme, rows);
    }

    /// <summary>One choice out of a few, with a line below it that explains the chosen one.</summary>
    protected void Choice(string? title, IReadOnlyList<(string Id, string Label)> options, string selected, string keyPrefix, string hint,
        Action<string, string> onPick)
    {
        if (title != null) Body.AddView(SettingRows.GroupTitle(Activity, Theme, title, first: Body.ChildCount <= 2));
        Body.AddView(SettingRows.Choice(Activity, Theme, options, selected, keyPrefix, onPick),
            new LayoutParams(MatchParent, WrapContent) { LeftMargin = Dp(12), RightMargin = Dp(12) });
        if (hint.Length == 0) return;
        var text = UiKit.BodyText(Activity, Theme, hint, 13f);
        text.SetPadding(Dp(16), Dp(9), Dp(16), 0);
        Body.AddView(text);
    }

    /// <summary>A setting of the app itself, which is saved right away.</summary>
    protected LinearLayout Toggle(string title, string detail, bool on, string key, Action<bool> set)
        => SettingRows.Toggle(Activity, Theme, title, detail, on, v =>
        {
            set(v);
            ConfigManager.Save();
        }, key);

    protected LinearLayout Action(string title, string detail, string action, string key, Action onClick,
        bool filled = false, bool danger = false)
        => SettingRows.Action(Activity, Theme, title, detail, action, onClick, key, filled, danger);

    protected LinearLayout Info(string title, string detail, bool wrong = false)
        => SettingRows.Info(Activity, Theme, title, detail, wrong);
}
