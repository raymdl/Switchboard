// Switchboard's main window: devices, games and settings, in the overlay's colours.
// It exists only while open; closed, the tray app runs exactly as it does without it.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A flat button without the white focus and default-button outline, which looks like a stray box on a dark window.
class FlatBtn : Button
{
    public FlatBtn() { FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; }
    protected override bool ShowFocusCues { get { return false; } }
    public override void NotifyDefault(bool value) { base.NotifyDefault(false); }
}

// An on/off switch: a pill with a knob, green when on. The owner sets Checked; a click only raises Click.
class ToggleSwitch : Control
{
    bool on;
    public bool Checked { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        Size = new Size(40, 22); Cursor = Cursors.Hand; TabStop = true;
    }

    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) OnClick(EventArgs.Empty); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath gp = Ui.RoundRect(r, r.Height / 2)) using (var b = new SolidBrush(on ? Ui.Accent : Color.FromArgb(70, 72, 84))) g.FillPath(b, gp);
        int d = r.Height - 6;
        using (var knob = new SolidBrush(on ? Color.White : Color.FromArgb(200, 200, 208))) g.FillEllipse(knob, on ? r.Right - 3 - d : 3, 3, d, d);
    }
}

// A segmented control: one rounded track with an equal-width segment per item, the chosen one a green pill.
// Many items wrap onto further rows of up to four. The owner sets the selection; a click only raises Picked.
class Segmented : Control
{
    const int RowGap = 6, PerRow = 4;
    public int RowH = 32;   // height of a row of segments
    string[] items = new string[0];
    int selected = -1, hover = -1;
    public event Action<int> Picked;
    public Color Track = Color.FromArgb(40, 41, 49);

    public Segmented()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }

    public void SetItems(string[] names, int sel)
    {
        bool same = names.Length == items.Length && sel == selected;
        for (int i = 0; same && i < names.Length; i++) same = names[i] == items[i];
        if (same) return;
        items = names; selected = sel; Invalidate();
    }

    int Rows { get { return Math.Max(1, (items.Length + PerRow - 1) / PerRow); } }
    public int HeightFor() { return Rows * RowH + (Rows - 1) * RowGap; }

    // Items are shared out evenly over the rows (5 items: 3 and 2), each row filling the full width.
    Rectangle ItemRect(int i)
    {
        int rows = Rows, perRow = (items.Length + rows - 1) / rows, row = i / perRow;
        int inRow = Math.Min(perRow, items.Length - row * perRow), col = i - row * perRow;
        int inner = Width - 6, x0 = 3 + inner * col / inRow, x1 = 3 + inner * (col + 1) / inRow;
        return new Rectangle(x0, row * (RowH + RowGap) + 3, x1 - x0, RowH - 6);
    }

    int ItemAt(Point p) { for (int i = 0; i < items.Length; i++) if (ItemRect(i).Contains(p)) return i; return -1; }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = ItemAt(e.Location); if (h != hover) { hover = h; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != -1) { hover = -1; Invalidate(); } }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int i = ItemAt(e.Location);
        if (e.Button == MouseButtons.Left && i >= 0 && Picked != null) Picked(i);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        for (int row = 0; row < Rows; row++)
            using (GraphicsPath gp = Ui.RoundRect(new Rectangle(0, row * (RowH + RowGap), Width - 1, RowH - 1), 8)) using (var b = new SolidBrush(Track)) g.FillPath(b, gp);
        for (int i = 0; i < items.Length; i++)
        {
            Rectangle r = ItemRect(i); bool on = i == selected;
            if (on || i == hover)
                using (GraphicsPath gp = Ui.RoundRect(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), 6)) using (var b = new SolidBrush(on ? Ui.Accent : Color.FromArgb(58, 60, 70))) g.FillPath(b, gp);
            Font f = on ? Ui.F9b : Ui.F9;
            Size sz = Ui.Measure(g, items[i], f);
            Ui.Text(g, items[i], f, on ? Ui.Bg : Color.FromArgb(222, 222, 228), r.X + (r.Width - sz.Width) / 2, r.Y + (r.Height - sz.Height) / 2);
        }
    }
}

// A drop-down that the mouse wheel cannot change unless its list is open. Left alone, a drop-down that still has the focus after a
// choice is spun to another value by scrolling the page it sits on. The wheel is passed to the scrolling panel instead.
class SteadyCombo : ComboBox
{
    public SteadyCombo() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }

    // The closed box: field colour, a grey edge (lighter while it has the focus or is open), the choice and a small arrow.
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Rectangle r = ClientRectangle;
        using (var b = new SolidBrush(Ui.FieldBg)) g.FillRectangle(b, r);
        using (var p = new Pen(Focused || DroppedDown ? Color.FromArgb(124, 126, 138) : Ui.Edge)) g.DrawRectangle(p, 0, 0, r.Width - 1, r.Height - 1);
        string text = SelectedIndex >= 0 ? GetItemText(Items[SelectedIndex]) : "";
        TextRenderer.DrawText(g, text, Font, new Rectangle(4, 0, r.Width - 24, r.Height), Enabled ? Color.White : Ui.Dim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        int cx = r.Width - 12, cy = r.Height / 2;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = new Pen(Enabled ? Ui.Dim : Ui.Edge, 1.4f)) g.DrawLines(p, new Point[] { new Point(cx - 4, cy - 2), new Point(cx, cy + 2), new Point(cx + 4, cy - 2) });
    }
    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

    [DllImport("user32.dll")] protected static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x020A && !DroppedDown)   // WM_MOUSEWHEEL
        {
            for (Control p = Parent; p != null; p = p.Parent)
            {
                var scroller = p as ScrollableControl;
                if (scroller != null && scroller.AutoScroll) { SendMessage(scroller.Handle, m.Msg, m.WParam, m.LParam); break; }
            }
            return;
        }
        base.WndProc(ref m);
    }

    // Windows slides the list open, drawing it half-painted with a white strip at the bottom and a jump at the end. Open it at once
    // instead: the slide is a system setting only, so it is switched off for this opening (in memory, not saved or broadcast) and
    // restored as soon as the list is shown.
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, ref bool value, int winIni);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, IntPtr value, int winIni);

    protected override void OnDropDown(EventArgs e)
    {
        bool slide = false;
        if (SystemParametersInfo(0x1004, 0, ref slide, 0) && slide)   // SPI_GETCOMBOBOXANIMATION
        {
            SystemParametersInfo(0x1005, 0, IntPtr.Zero, 0);          // SPI_SETCOMBOBOXANIMATION off
            BeginInvoke((Action)delegate { SystemParametersInfo(0x1005, 0, (IntPtr)1, 0); });
        }
        base.OnDropDown(e);
    }
}

// Draws a grey edge round a drop-down's open list, over the one Windows gives it.
class ListEdge : NativeWindow
{
    Control box;
    public ListEdge(Control box) { this.box = box; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    protected override void WndProc(ref Message m)
    {
        int msg = m.Msg;
        base.WndProc(ref m);
        if (msg == 0x0082) { ReleaseHandle(); return; }                      // WM_NCDESTROY
        if (msg != 0x0085 && msg != 0x000F && msg != 0x0018 && msg != 0x0047) return;   // its frame or its inside painted, shown, moved or resized
        RECT r; if (!GetWindowRect(Handle, out r)) return;
        IntPtr dc = GetWindowDC(Handle); if (dc == IntPtr.Zero) return;
        try
        {
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            using (Graphics g = Graphics.FromHdc(dc)) using (var p = new Pen(Color.FromArgb(124, 126, 138))) using (var inside = new Pen(Ui.FieldBg))
            {
                g.DrawRectangle(p, 0, 0, w - 1, h - 1);
                // Where the list lies against its box, the box's own edge is the line between the two: a second one would make it look thick.
                if (box.IsDisposed || !box.IsHandleCreated) return;
                Rectangle b = box.RectangleToScreen(box.ClientRectangle);
                int x0 = Math.Max(1, b.Left + 1 - r.Left), x1 = Math.Min(w - 2, b.Right - 2 - r.Left);
                if (x1 <= x0) return;
                if (Math.Abs(r.Top - b.Bottom) <= 1) g.DrawLine(inside, x0, 0, x1, 0);
                else if (Math.Abs(r.Bottom - b.Top) <= 1) g.DrawLine(inside, x0, h - 1, x1, h - 1);
            }
        }
        finally { ReleaseDC(Handle, dc); }
    }
}

// A drop-down whose open list shows a second, dimmer line of detail under each choice that has one. The closed box shows the choice alone.
class DetailCombo : SteadyCombo
{
    public Func<int, string> Detail;   // list index -> detail text, "" for none
    static readonly Color Faint = Color.FromArgb(150, 150, 160);

    public DetailCombo() { DrawMode = DrawMode.OwnerDrawVariable; IntegralHeight = false; DropDownHeight = 260; }   // room for six two-line choices: no scroll bar over the detail text

    string DetailAt(int i) { string d = Detail != null && i >= 0 ? Detail(i) : ""; return d ?? ""; }

    protected override void OnDropDown(EventArgs e)
    {
        int w = Width;
        for (int i = 0; i < Items.Count; i++)
            w = Math.Max(w, Math.Max(TextRenderer.MeasureText(Items[i].ToString(), Font).Width, TextRenderer.MeasureText(DetailAt(i), Ui.F85).Width) + 18);
        DropDownWidth = w;
        // The heights are asked for once and kept: say them again, as a choice's detail may have come or gone since.
        for (int i = 0; i < Items.Count; i++) SendMessage(Handle, 0x0153, (IntPtr)i, (IntPtr)(DetailAt(i).Length > 0 ? 38 : 22));   // CB_SETITEMHEIGHT
        base.OnDropDown(e);
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string ids);
    IntPtr themedList;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    // Windows sizes the open list by a row count of its own; make it tall enough for every choice, so no scroll bar covers the detail text.
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x0134 || !DroppedDown) return;   // WM_CTLCOLORLISTBOX: lParam is the list's window
        if (themedList != m.LParam) { themedList = m.LParam; SetWindowTheme(m.LParam, "DarkMode_Explorer", null); new ListEdge(this).AssignHandle(m.LParam); }   // a grey edge, not the accent-coloured one
        int want = 2; for (int i = 0; i < Items.Count; i++) want += DetailAt(i).Length > 0 ? 38 : 22;
        RECT r;
        if (GetWindowRect(m.LParam, out r) && r.Bottom - r.Top != want && r.Top + want <= Screen.FromControl(this).WorkingArea.Bottom)
            SetWindowPos(m.LParam, IntPtr.Zero, 0, 0, r.Right - r.Left, want, 0x0002 | 0x0004 | 0x0010);   // no move, no z-order change, no activation
    }

    protected override void OnMeasureItem(MeasureItemEventArgs e)
    {
        e.ItemHeight = DetailAt(e.Index).Length > 0 ? 38 : 22;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool box = (e.State & DrawItemState.ComboBoxEdit) != 0, picked = (e.State & DrawItemState.Selected) != 0 && !box;
        using (var b = new SolidBrush(picked ? Ui.Hover : Ui.FieldBg)) e.Graphics.FillRectangle(b, e.Bounds);
        string text = Items[e.Index].ToString(), detail = box ? "" : DetailAt(e.Index);
        TextFormatFlags f = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        if (detail.Length == 0) { TextRenderer.DrawText(e.Graphics, text, Font, new Rectangle(e.Bounds.X + 3, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height), Color.White, f | TextFormatFlags.VerticalCenter); return; }
        TextRenderer.DrawText(e.Graphics, text, Font, new Rectangle(e.Bounds.X + 3, e.Bounds.Y + 2, e.Bounds.Width - 4, 18), Color.White, f);
        TextRenderer.DrawText(e.Graphics, detail, Ui.F85, new Rectangle(e.Bounds.X + 3, e.Bounds.Y + 19, e.Bounds.Width - 4, 17), Faint, f);
    }
}

// A thin brightness slider in the app's colours. Drag it or use the arrow keys; Released fires when the mouse button or key is let go.
class LightSlider : Control
{
    public int Min = 20, Max = 100, Step = 5;
    public Color Fill = Ui.Accent;
    public bool Dragging { get { return drag; } }
    public event EventHandler ValueChanged, Released;
    int val = 60; bool drag;
    const int Pad = 8;

    public LightSlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        Size = new Size(170, 20); BackColor = Ui.Bg; TabStop = true; Cursor = Cursors.Hand;
    }

    public int Value
    {
        get { return val; }
        set
        {
            int v = Math.Max(Min, Math.Min(Max, (value + Step / 2) / Step * Step));
            if (v == val) return;
            val = v; Invalidate();
            if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }
    }

    void FromX(int x) { Value = Min + (int)Math.Round((Max - Min) * Math.Max(0.0, Math.Min(1.0, (x - Pad) / (double)(Width - 2 * Pad)))); }
    void Let() { if (Released != null) Released(this, EventArgs.Empty); }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return; Focus(); drag = true; FromX(e.X); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (drag) FromX(e.X); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (!drag) return; drag = false; Let(); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Left) Value = val - Step; else if (e.KeyCode == Keys.Right) Value = val + Step; }
    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) Let(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        int y = Height / 2, x = Pad + (int)Math.Round((Width - 2 * Pad) * (val - Min) / (double)(Max - Min));
        using (var track = new Pen(Ui.Edge, 4f)) { track.StartCap = track.EndCap = System.Drawing.Drawing2D.LineCap.Round; g.DrawLine(track, Pad, y, Width - Pad, y); }
        using (var fill = new Pen(Enabled ? Fill : Ui.Dim, 4f)) { fill.StartCap = fill.EndCap = System.Drawing.Drawing2D.LineCap.Round; if (x > Pad) g.DrawLine(fill, Pad, y, x, y); }
        using (var knob = new SolidBrush(Color.White)) g.FillEllipse(knob, x - 6, y - 6, 12, 12);
        if (Focused) using (var ring = new Pen(Ui.Accent, 1.5f)) g.DrawEllipse(ring, x - 8, y - 8, 16, 16);
    }
}

// A rounded label that is on or off at a click: green while it is on.
class Pill : Control
{
    bool on;
    public event EventHandler CheckedChanged;
    public Pill(string text, bool on, Color back)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Text = text; this.on = on; Font = Ui.F9; BackColor = back; Cursor = Cursors.Hand;
        Size = new Size(TextRenderer.MeasureText(text, Ui.F9).Width + 20, 24);
    }
    public bool Checked { get { return on; } set { if (on == value) return; on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); } }
    protected override void OnClick(EventArgs e) { base.OnClick(e); Checked = !on; }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
        using (GraphicsPath gp = Ui.RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), 11)) using (var b = new SolidBrush(on ? Color.FromArgb(47, 95, 58) : Color.FromArgb(48, 50, 59))) g.FillPath(b, gp);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, on ? Color.White : Ui.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

// While a menu of ours is open, a click on the window it belongs to only closes the menu: it does not also press what is under the mouse.
class MenuShield : IMessageFilter
{
    Form owner; ContextMenuStrip[] menus; bool eatUp;
    public MenuShield(Form owner, params ContextMenuStrip[] menus) { this.owner = owner; this.menus = menus; Application.AddMessageFilter(this); }
    public void Remove() { Application.RemoveMessageFilter(this); }
    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg == 0x202 || m.Msg == 0x205) { bool eat = eatUp; eatUp = false; return eat; }                    // a button let go: goes with the press that was kept back
        if (m.Msg != 0x201 && m.Msg != 0x203 && m.Msg != 0x204 && m.Msg != 0x206) return false;                    // not a button pressed
        eatUp = false;
        if (owner.IsDisposed) return false;
        ContextMenuStrip open = Array.Find(menus, delegate(ContextMenuStrip s) { return s.Visible; });
        if (open == null) return false;
        Control c = Control.FromChildHandle(m.HWnd);
        if (c == null || c.FindForm() != owner) return false;
        open.Close(); eatUp = true;
        return true;
    }
}

// The six dots to drag a row by.
class Grip : Control
{
    public Grip()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Size = new Size(14, 20); BackColor = Ui.Bg; Cursor = Cursors.SizeNS;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        using (var b = new SolidBrush(Color.FromArgb(96, 98, 110)))
            for (int c = 0; c < 2; c++) for (int r = 0; r < 3; r++) e.Graphics.FillRectangle(b, 4 + c * 4, 5 + r * 4, 2, 2);
    }
}

// A list of things to show, a line each: a click switches a line on (green dot) or off, and a line with a grip can be dragged to
// another place. Lines without one stay first.
class OrderList : Control
{
    public class Item { public int Key; public string Text; public bool On, Fixed; }
    public List<Item> Items = new List<Item>();
    public event EventHandler Changed;
    public const int RowH = 22;
    int down = -1, downY; bool dragging;

    public OrderList()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Ui.Card; Font = Ui.F9; Cursor = Cursors.Hand;
    }
    public void Add(int key, string text, bool on, bool fixedLine)
    {
        var it = new Item(); it.Key = key; it.Text = text; it.On = on; it.Fixed = fixedLine;
        Items.Add(it); Height = Items.Count * RowH;
    }
    void Fire() { if (Changed != null) Changed(this, EventArgs.Empty); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || e.Y < 0 || e.Y / RowH >= Items.Count) return;
        down = e.Y / RowH; downY = e.Y; dragging = false; Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (down < 0 || e.Button != MouseButtons.Left) return;
        if (!dragging && Math.Abs(e.Y - downY) > 4 && !Items[down].Fixed) { dragging = true; Invalidate(); }
        if (!dragging) return;
        int first = 0; while (first < Items.Count && Items[first].Fixed) first++;
        int to = Math.Max(first, Math.Min(Items.Count - 1, (int)Math.Floor(e.Y / (double)RowH)));
        if (to == down) return;
        Item it = Items[down]; Items.RemoveAt(down); Items.Insert(to, it); down = to;
        Invalidate(); Fire();
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (down >= 0 && !dragging && e.Button == MouseButtons.Left) { Items[down].On = !Items[down].On; Fire(); }
        down = -1; dragging = false; Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
        Color grey = Color.FromArgb(96, 98, 110);
        for (int i = 0; i < Items.Count; i++)
        {
            Item it = Items[i]; int y = i * RowH, mid = y + RowH / 2 - 1;
            bool held = i == down && !it.Fixed;   // pressed, perhaps to be dragged: lit, with an outline while it moves
            if (it.On || held)
                using (GraphicsPath gp = Ui.RoundRect(new Rectangle(0, y, Width - 1, RowH - 3), 4)) using (var b = new SolidBrush(held ? Ui.Hover : Color.FromArgb(46, 48, 57))) g.FillPath(b, gp);
            if (held && dragging) using (GraphicsPath gp = Ui.RoundRect(new Rectangle(0, y, Width - 2, RowH - 4), 4)) using (var p = new Pen(Ui.Accent)) g.DrawPath(p, gp);
            if (it.On) using (var b = new SolidBrush(Enabled ? Ui.Accent : Color.FromArgb(70, 120, 82))) g.FillEllipse(b, 8, mid - 4, 8, 8);
            else using (var p = new Pen(grey)) g.DrawEllipse(p, 8, mid - 4, 8, 8);
            Ui.Text(g, it.Text, Font, it.On && Enabled ? Color.White : Ui.Dim, 25, mid - Ui.Measure(g, it.Text, Font).Height / 2);
            if (!it.Fixed && Enabled) using (var b = new SolidBrush(grey))
                for (int c = 0; c < 2; c++) for (int r = 0; r < 3; r++) g.FillRectangle(b, Width - 16 + c * 4, mid - 5 + r * 4, 2, 2);
        }
    }
}

// Shared colours, fonts and dark-styled controls.
static class Ui
{
    public static readonly Color Bg = Color.FromArgb(24, 24, 28), Card = Color.FromArgb(34, 35, 42), FieldBg = Color.FromArgb(38, 39, 46),
        Raised = Color.FromArgb(52, 54, 63), Hover = Color.FromArgb(56, 58, 68), Edge = Color.FromArgb(64, 66, 76), Dim = Color.FromArgb(170, 170, 180),
        Accent = Color.FromArgb(90, 200, 110), Amber = Color.FromArgb(235, 180, 50), Danger = Color.FromArgb(230, 70, 60);
    public const int RowW = 500;
    public static readonly Font F9 = new Font("Segoe UI", 9f), F85 = new Font("Segoe UI", 8.5f), F9b = new Font("Segoe UI", 9f, FontStyle.Bold),
        F11b = new Font("Segoe UI", 11f, FontStyle.Bold), F14b = new Font("Segoe UI Semibold", 14.5f), F16b = new Font("Segoe UI", 16f, FontStyle.Bold);

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

    public static void DarkTitleBar(Form f)
    {
        int on = 1, caption = Bg.R | Bg.G << 8 | Bg.B << 16, white = 0xFFFFFF;
        DwmSetWindowAttribute(f.Handle, 20, ref on, 4);          // dark title bar
        DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);     // caption colour (Windows 11)
        DwmSetWindowAttribute(f.Handle, 36, ref white, 4);       // caption text colour (Windows 11)
    }

    // Rounded corners and a thin border for a borderless window (Windows 11).
    public static void RoundCorners(Form f)
    {
        int round = 2, edge = Edge.R | Edge.G << 8 | Edge.B << 16;   // DWMWCP_ROUND
        DwmSetWindowAttribute(f.Handle, 33, ref round, 4);
        DwmSetWindowAttribute(f.Handle, 34, ref edge, 4);
    }

    // Dark scroll bars on a scrolling panel, once it has a window handle.
    public static void DarkScroll(Control c)
    {
        if (c.IsHandleCreated) SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
        c.HandleCreated += delegate { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); };
    }

    public static Label MakeLabel(string text, bool dim, Font font)
    {
        var l = new Label(); l.Text = text; l.AutoSize = true; l.ForeColor = dim ? Dim : Color.White; l.BackColor = Color.Transparent; l.Font = font;
        return l;
    }

    public static TextBox MakeText(string value, int width)
    {
        var t = new TextBox(); t.Text = value; t.Width = width; t.BorderStyle = BorderStyle.FixedSingle; t.BackColor = FieldBg; t.ForeColor = Color.White;
        return t;
    }

    public static ComboBox MakeCombo(int width) { return MakeCombo(width, null); }

    // With a detail function, the open list shows a second line under each choice.
    public static ComboBox MakeCombo(int width, Func<int, string> detail)
    {
        var c = new DetailCombo(); c.Detail = detail;   // all of them drawn by us, so that every open list looks the same
        c.DropDownStyle = ComboBoxStyle.DropDownList; c.Width = width; c.BackColor = FieldBg; c.ForeColor = Color.White;
        c.HandleCreated += delegate { SetWindowTheme(c.Handle, "DarkMode_CFD", null); };   // Windows' dark drop-down, arrow included
        return c;
    }

    public static CheckBox MakeCheck(string text, bool on)
    {
        var c = new CheckBox(); c.Text = text; c.Checked = on; c.AutoSize = true; c.FlatStyle = FlatStyle.Flat; c.ForeColor = Color.White;
        c.FlatAppearance.BorderColor = Dim; c.FlatAppearance.CheckedBackColor = FieldBg;
        return c;
    }

    public static Button MakeButton(string text, int width, bool accent)
    {
        var b = new FlatBtn(); b.Text = text; b.Size = new Size(width, 30);
        SetAccent(b, accent, FieldBg);
        return b;
    }

    public static void SetAccent(Button b, bool accent, Color normal)
    {
        b.BackColor = accent ? Accent : normal; b.ForeColor = accent ? Bg : Color.White; b.Font = accent ? F9b : F9;
        b.FlatAppearance.MouseOverBackColor = accent ? Color.FromArgb(120, 215, 135) : Color.FromArgb(70, 72, 84);
    }

    // A fixed-height strip with controls at given x positions, centred vertically. Arguments are pairs: control, x.
    public static Panel MakeRow(int height, params object[] controlsAndX)
    {
        var p = new Panel(); p.Size = new Size(RowW, height); p.BackColor = Bg;
        for (int i = 0; i + 1 < controlsAndX.Length; i += 2)
        {
            var c = (Control)controlsAndX[i]; int x = (int)controlsAndX[i + 1];
            var tb = c as TextBox;
            if (tb != null && tb.BorderStyle == BorderStyle.FixedSingle)
            {
                // A text box on its own is shorter than a drop-down and starts its text at the very edge. Put it in a frame the height of a
                // drop-down, with the same space before the text.
                var frame = new Panel(); frame.BackColor = tb.BackColor; frame.BorderStyle = BorderStyle.FixedSingle; frame.Size = new Size(tb.Width, 24); frame.Cursor = Cursors.IBeam;
                tb.BorderStyle = BorderStyle.None; tb.Width = frame.Width - 12;
                tb.Location = new Point(5, Math.Max(0, (frame.ClientSize.Height - tb.Height) / 2));
                frame.Controls.Add(tb);
                frame.Click += delegate { tb.Focus(); };
                c = frame;
            }
            int h = c.AutoSize && !(c is TextBox) ? c.PreferredSize.Height : c.Height;
            c.Location = new Point(x, Math.Max(0, (height - h) / 2));
            p.Controls.Add(c);
        }
        return p;
    }

    // A small box in the app's colours with a question and its answers as buttons, the first one the likely one. Returns the number of
    // the button pressed (0 = first), or -1 if the box was closed without an answer.
    public static int Ask(Form owner, string title, string text, params string[] answers)
    {
        using (var f = new Form())
        {
            f.Text = title; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false; f.ShowInTaskbar = false;
            f.StartPosition = FormStartPosition.CenterParent; f.BackColor = Bg; f.ForeColor = Color.White; f.Font = F9; f.ShowIcon = false;
            f.HandleCreated += delegate { DarkTitleBar(f); };
            Label l = MakeLabel(text, false, F9); l.MaximumSize = new Size(380, 0); l.Location = new Point(20, 20);
            f.Controls.Add(l);
            int picked = -1, x = 20 + 380, y = 20 + l.PreferredHeight + 22;
            for (int i = answers.Length - 1; i >= 0; i--)
            {
                int n = i;
                Button b = MakeButton(answers[i], TextRenderer.MeasureText(answers[i], F9b).Width + 32, i == 0);
                x -= b.Width; b.Location = new Point(x, y); x -= 8;
                b.Click += delegate { picked = n; f.Close(); };
                f.Controls.Add(b);
                if (i == 0) f.AcceptButton = b;
            }
            f.ClientSize = new Size(420, y + 30 + 18);
            f.ShowDialog(owner);
            return picked;
        }
    }

    // A group's title, with a line under it across the page.
    public static Panel Section(string text)
    {
        var p = new Panel(); p.Size = new Size(RowW, 29); p.BackColor = Bg;
        p.Paint += delegate(object s, PaintEventArgs e)
        {
            Text(e.Graphics, text, F9b, Color.FromArgb(215, 215, 222), 16, 6);
            using (var line = new Pen(Color.FromArgb(52, 54, 63))) e.Graphics.DrawLine(line, 16, 25, RowW - 17, 25);
        };
        return p;
    }

    public static Panel Heading(string text, string note)
    {
        var p = new Panel(); p.Size = new Size(RowW, note == null ? 40 : 58); p.BackColor = Bg;
        Label h = MakeLabel(text, false, F11b); h.Location = new Point(14, 14); p.Controls.Add(h);
        if (note != null) { Label n = MakeLabel(note, true, F85); n.Location = new Point(16, 38); p.Controls.Add(n); }
        return p;
    }

    // Painted text goes through GDI (as the controls' own text does), which is crisper on a dark background than GDI+'s DrawString.
    const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping;
    public static void Text(Graphics g, string s, Font f, Color c, int x, int y) { TextRenderer.DrawText(g, s, f, new Point(x, y), c, Flags); }
    public static Size Measure(Graphics g, string s, Font f) { return TextRenderer.MeasureText(g, s, f, new Size(int.MaxValue, int.MaxValue), Flags); }

    public static GraphicsPath RoundRect(Rectangle b, int radius)
    {
        int d = radius * 2; var gp = new GraphicsPath();
        gp.AddArc(b.X, b.Y, d, d, 180, 90); gp.AddArc(b.Right - d, b.Y, d, d, 270, 90);
        gp.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90); gp.AddArc(b.X, b.Bottom - d, d, d, 90, 90); gp.CloseFigure();
        return gp;
    }

    // Removes and disposes every child, so rebuilt pages do not pile up window handles.
    public static void ClearAndDispose(Control parent)
    {
        var old = new List<Control>(); foreach (Control c in parent.Controls) old.Add(c);
        parent.Controls.Clear();
        foreach (Control c in old) c.Dispose();
    }
}

// The tray icon's right-click panel: each device's battery, the modes and the auto-switch toggle, like a small Devices page.
// It stays open while it is used, so a switch shows its effect, and closes on a click elsewhere or Esc.
class Flyout : Form
{
    const int Pad = 12, RowH = 28, AutoH = 26, HeadY = 4, HeadH = 26, MinW = 236, MaxW = 320;
    int W = MinW;

    // What follows a device's name: the profile or slot in effect, then any state worth saying.
    static string SubText(DeviceInfo d)
    {
        bool known = d.Percent >= 0 && d.Percent <= 100;
        if (d.StateKind == 3) return d.State;
        return d.Short + (d.State != "Connected" || !known ? (d.Short.Length > 0 ? "  ·  " : "") + d.State : "");
    }
    HubActions a;
    HubStatus st = new HubStatus();
    List<DeviceInfo> shown = new List<DeviceInfo>();
    Segmented seg = new Segmented();
    ToggleSwitch auto = new ToggleSwitch(), wid = new ToggleSwitch();
    Button open, exit;
    int hover = -1, sep1, autoY, widY, sep2, devTop;
    // Under the devices, the audio chosen for the widget: the ChatMix dial (shown only) and a slider for each of Sonar's levels.
    // A click on a level's figure mutes it.
    static readonly Color Blue = Color.FromArgb(100, 160, 240), MutedFill = Color.FromArgb(96, 100, 112);
    LightSlider[] vol = new LightSlider[7];
    List<int> audio = new List<int>();   // as in the widget: 0 = the ChatMix dial, 1-7 = a level, 20 = the note that GG is not running, 21 = the output device
    int sep3, audTop; bool syncing;

    public Flyout(HubActions a, HubStatus s)
    {
        this.a = a;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Ui.Bg; ForeColor = Color.White; Font = Ui.F9; DoubleBuffered = true;
        auto.BackColor = Ui.Bg; auto.Click += delegate { a.TogglePause(); };
        wid.BackColor = Ui.Bg; wid.Click += delegate { a.ToggleWidget(); }; wid.Size = new Size(30, 16);
        auto.Size = new Size(30, 16); seg.RowH = 30;   // compact, to sit with the thin battery bars
        open = Ui.MakeButton("Open", 50, false); open.Height = 24;
        open.Click += delegate { a.OpenWindow(0); Close(); };
        exit = Ui.MakeButton("Exit", 44, false); exit.Height = 24; exit.ForeColor = Ui.Dim; exit.Click += delegate { a.Exit(); };
        foreach (Button b in new Button[] { open, exit }) { b.BackColor = Ui.Bg; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(46, 48, 57); b.FlatAppearance.MouseDownBackColor = Color.FromArgb(46, 48, 57); }
        seg.BackColor = Ui.Bg; seg.Picked += delegate(int i) { a.SetMode(i); };
        Controls.AddRange(new Control[] { seg, auto, wid, open, exit });
        for (int i = 0; i < vol.Length; i++)
        {
            int ch = i; var sl = new LightSlider();
            sl.Min = 0; sl.Step = 1; sl.Fill = Blue; sl.Visible = false; sl.TabStop = false;
            sl.ValueChanged += delegate { if (!syncing && a.SetVolume != null) a.SetVolume(ch, sl.Value); };
            vol[i] = sl; Controls.Add(sl);
        }
        SetStatus(s);
    }

    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } }   // tool window: not in Alt+Tab
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.RoundCorners(this); }
    // Closes when another program (or another of our windows) takes over. Checked a moment later, so that a passing loss of focus
    // while a mode is being switched does not close it.
    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!IsHandleCreated || IsDisposed) return;
        BeginInvoke((MethodInvoker)delegate
        {
            if (IsDisposed || Form.ActiveForm == this) return;
            if (Form.ActiveForm is Overlay) { Activate(); return; }
            if (outMenu.Visible) return;   // its own menu is up: stay
            Close();
        });
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) { if (keyData == Keys.Escape) { Close(); return true; } return base.ProcessCmdKey(ref msg, keyData); }

    // Above the tray icon (or wherever the mouse is), kept on the screen.
    public void PlaceNear(Point cursor)
    {
        Rectangle wa = Screen.FromPoint(cursor).WorkingArea;
        int x = Math.Max(wa.Left + 8, Math.Min(cursor.X - Width / 2, wa.Right - Width - 8));
        int y = Math.Max(wa.Top + 8, Math.Min(cursor.Y - Height - 14, wa.Bottom - Height - 8));
        Location = new Point(x, y);
    }

    public void SetStatus(HubStatus s)
    {
        st = s;
        shown.Clear(); foreach (DeviceInfo d in s.Devices) if (d.Present) shown.Add(d);
        seg.SetItems(s.ModeNames, s.CurMode);
        // As wide as the longest device line needs (name, profile and state, bar, percentage), within limits: narrow when all is quiet,
        // a little wider while something is charging.
        int need = Math.Max(MinW, 2 * Pad + Math.Min(4, s.ModeNames.Length) * 76);
        foreach (DeviceInfo d in shown)
        {
            string sub = SubText(d); bool known = d.Percent >= 0 && d.Percent <= 100;
            int text = TextRenderer.MeasureText(d.Title, Ui.F9).Width + (sub.Length > 0 ? 8 + TextRenderer.MeasureText(sub, Ui.F85).Width : 0);
            need = Math.Max(need, Pad + 2 + text + (known ? 14 + 40 + 40 : 0) + Pad + 2);
        }
        W = Math.Min(MaxW, need);
        auto.Checked = !s.Paused; wid.Checked = s.WidgetOn;
        audio.Clear();
        int mask = a.Cfg != null ? a.Cfg().WidgetAudio : 0;
        if (a.Cfg != null) HubStatus.AudioRows(a.Cfg(), s, audio);
        audio.RemoveAll(delegate(int v) { return v == 31; });   // the AirPods' in-ear row is the widget's; here the pair has its line among the devices
        if ((mask & 128) != 0 && s.Output.Length > 0) audio.Insert(0, 21);
        if (a.Cfg != null && HubStatus.GgNote(a.Cfg(), s)) audio.Add(20);
        syncing = true;
        for (int i = 0; i < vol.Length; i++)
        {
            bool on = audio.Contains(i + 1);
            vol[i].Visible = on;
            if (!on) continue;
            if (!vol[i].Dragging) vol[i].Value = s.Vol[i];
            Color fill = (i < s.VolMuted.Length && s.VolMuted[i]) || (s.MixOff && i < 6) ? MutedFill : Blue;
            if (vol[i].Fill != fill) { vol[i].Fill = fill; vol[i].Invalidate(); }
        }
        syncing = false;
        Arrange();
        Invalidate();
    }

    void Arrange()
    {
        // Top to bottom: name with Open and Exit (as far from the mouse as the panel gets), the mode control and auto-switch, then the devices.
        open.Location = new Point(W - 8 - exit.Width - 4 - open.Width, HeadY + (HeadH - open.Height) / 2);
        exit.Location = new Point(W - 8 - exit.Width, open.Top);
        int y = HeadY + HeadH + 2;
        sep1 = y; y += 7;
        seg.SetBounds(Pad, y, W - 2 * Pad, seg.HeightFor());
        y += seg.Height + 3;
        autoY = y; auto.Location = new Point(W - Pad - auto.Width, y + (AutoH - auto.Height) / 2); y += AutoH;
        widY = y; wid.Location = new Point(W - Pad - wid.Width, y + (AutoH - wid.Height) / 2); y += AutoH + 3;
        sep2 = y; y += 6;
        devTop = y;
        y += shown.Count * RowH + 5;
        if (audio.Count > 0)
        {
            sep3 = y; y += 6; audTop = y;
            for (int i = 0; i < audio.Count; i++) if (audio[i] > 0 && audio[i] <= 7) vol[audio[i] - 1].SetBounds(Pad + 50, audTop + i * RowH + (RowH - 20) / 2, W - 2 * Pad - 50 - 42, 20);
            y += audio.Count * RowH + 5;
        }
        int bottom = Bottom;
        ClientSize = new Size(W, y);
        if (Visible)
        {
            Top = bottom - Height;   // a change in height grows upwards, away from the taskbar
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            if (Right > wa.Right - 8) Left = wa.Right - 8 - Width;   // and a change in width stays on the screen
        }
    }

    Rectangle RowRect(int i) { return new Rectangle(5, devTop + i * RowH, W - 10, RowH); }
    int RowAt(Point p) { for (int i = 0; i < shown.Count; i++) if (RowRect(i).Contains(p)) return i; return -1; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = RowAt(e.Location);
        Cursor = h >= 0 || MuteAt(e.Location) >= 0 || OutAt(e.Location) ? Cursors.Hand : Cursors.Default;
        if (h != hover) { hover = h; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != -1) { hover = -1; Invalidate(); } }
    // The channel whose figure is at p, -1 when none is.
    int MuteAt(Point p)
    {
        for (int i = 0; i < audio.Count; i++) if (audio[i] > 0 && audio[i] <= 7 && new Rectangle(W - Pad - 44, audTop + i * RowH, 46, RowH).Contains(p)) return audio[i] - 1;
        return -1;
    }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        int m = MuteAt(e.Location);
        if (RowAt(e.Location) >= 0) { a.OpenWindow(0); Close(); }
        else if (m >= 0 && a.ToggleMute != null) a.ToggleMute(m);
        else if (OutAt(e.Location)) ShowOutputMenu();
    }

    // The output device's row: a click on it lists the devices to change to, as on the widget.
    ContextMenuStrip outMenu = new ContextMenuStrip();
    bool OutAt(Point p)
    {
        for (int i = 0; i < audio.Count; i++) if (audio[i] == 21 && new Rectangle(5, audTop + i * RowH, W - 10, RowH).Contains(p)) return true;
        return false;
    }
    void ShowOutputMenu()
    {
        if (a.OutputDevices == null) return;
        outMenu.ShowCheckMargin = false; outMenu.ShowImageMargin = false;   // the tick is drawn at the right, as in the other menus
        outMenu.Items.Clear();
        foreach (Tuple<string, string, bool> d in a.OutputDevices())
        {
            string id = d.Item1;
            var item = new ToolStripMenuItem(d.Item2, null, delegate { a.SetOutput(id); });
            item.Checked = d.Item3; outMenu.Items.Add(item);
        }
        if (outMenu.Items.Count == 0) return;
        if (!outMenuHooked) { outMenuHooked = true; outMenu.Closed += delegate(object s, ToolStripDropDownClosedEventArgs e)
        {
            // A device chosen, or the menu closed by a click on the panel: the panel takes over again. Closed by a click elsewhere: the panel goes too.
            bool stay = e.CloseReason == ToolStripDropDownCloseReason.ItemClicked || Bounds.Contains(Cursor.Position);
            if (IsHandleCreated && !IsDisposed) BeginInvoke((MethodInvoker)delegate { if (IsDisposed || Form.ActiveForm == this) return; if (stay) Activate(); else Close(); });
        }; }
        // Under the device's name (above it if there is no room), and kept on the panel's own screen.
        int row = audio.IndexOf(21); Rectangle wa = Screen.FromControl(this).WorkingArea; Size sz = outMenu.GetPreferredSize(Size.Empty);
        Point at = PointToScreen(new Point(Pad + 56, audTop + (row + 1) * RowH - 2));
        if (at.Y + sz.Height > wa.Bottom) at.Y = PointToScreen(new Point(0, audTop + row * RowH + 2)).Y - sz.Height;
        at.X = Math.Max(wa.Left, Math.Min(at.X, wa.Right - sz.Width));
        outMenu.Show(at);
    }
    bool outMenuHooked;
    MenuShield shield;
    protected override void OnLoad(EventArgs e) { base.OnLoad(e); shield = new MenuShield(this, outMenu); }
    protected override void Dispose(bool disposing) { if (disposing) { if (shield != null) shield.Remove(); outMenu.Dispose(); } base.Dispose(disposing); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < shown.Count; i++)
        {
            DeviceInfo d = shown[i]; Rectangle r = RowRect(i);
            if (i == hover) using (GraphicsPath gp = Ui.RoundRect(r, 5)) using (var b = new SolidBrush(Color.FromArgb(46, 48, 57))) g.FillPath(b, gp);
            int left = Pad + 2, right = W - Pad - 2, mid = r.Y + r.Height / 2;
            bool known = d.Percent >= 0 && d.Percent <= 100;
            Size nameSize = Ui.Measure(g, d.Title, Ui.F9);
            Ui.Text(g, d.Title, Ui.F9, Color.White, left, mid - nameSize.Height / 2);
            // After the name, dimmer: the profile or slot in effect, then any state worth saying. Cut short with an ellipsis before it reaches the bar.
            string sub = SubText(d);
            int subX = left + nameSize.Width + 8, subRight = known ? right - 40 - 40 - 10 : right;
            if (sub.Length > 0 && subRight > subX) TextRenderer.DrawText(g, sub, Ui.F85, new Rectangle(subX, r.Y, subRight - subX, r.Height), d.StateKind == 3 ? Ui.Amber : Ui.Dim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            if (!known) continue;
            string pct = d.Percent + "%";
            Size ps = Ui.Measure(g, pct, Ui.F9);
            Ui.Text(g, pct, Ui.F9, d.Grey ? Ui.Dim : d.Percent <= 20 ? Hub.LevelColor(d.Percent, false) : Color.FromArgb(225, 225, 230), right - ps.Width, mid - ps.Height / 2);
            // A slim pill for the level; while charging its tip is white, as on the tray icon.
            var bar = new Rectangle(right - 40 - 40, mid - 2, 40, 4);
            int fillW = Math.Max(4, bar.Width * d.Percent / 100);
            using (GraphicsPath gp = Ui.RoundRect(bar, 2)) using (var track = new SolidBrush(Color.FromArgb(52, 54, 63))) g.FillPath(track, gp);
            using (GraphicsPath gp = Ui.RoundRect(new Rectangle(bar.X, bar.Y, fillW, bar.Height), 2)) using (var fill = new SolidBrush(Hub.LevelColor(d.Percent, d.Grey))) g.FillPath(fill, gp);
            if (d.Charging) using (GraphicsPath gp = Ui.RoundRect(new Rectangle(Math.Min(bar.X + fillW - 2, bar.Right - 6), bar.Y, 6, bar.Height), 2)) g.FillPath(Brushes.White, gp);
        }
        g.SmoothingMode = SmoothingMode.None;
        for (int i = 0; i < audio.Count; i++)
        {
            int rowY = audTop + i * RowH, mid = rowY + RowH / 2, ch = audio[i] - 1, right = W - Pad - 2;
            if (ch == 20)
            {
                Ui.Text(g, "Audio", Ui.F9, Ui.Dim, Pad + 2, mid - Ui.Measure(g, "X", Ui.F9).Height / 2);
                TextRenderer.DrawText(g, st.Output, Ui.F9, new Rectangle(Pad + 58, rowY, right - Pad - 58, RowH), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                continue;
            }
            if (ch == 19) { Ui.Text(g, "SteelSeries GG is not running", Ui.F9, Ui.Amber, Pad + 2, mid - Ui.Measure(g, "X", Ui.F9).Height / 2); continue; }
            string name, val; Color nameC = Color.White, valC = Color.FromArgb(225, 225, 230);
            if (ch < 0)
            {
                double pos = 0.5 + (st.MixChat - st.MixGame) / 200.0;   // 0 = all game, 1 = all chat
                bool even = Math.Abs(pos - 0.5) <= 0.03;
                name = "ChatMix"; val = even ? "" : pos < 0.5 ? "Game" : "Chat";
                if (st.MixGame < 0) { val = "Off"; nameC = valC = Ui.Dim; } else if (!even) nameC = valC = Ui.Amber;
                var bar = new Rectangle(Pad + 58, mid - 2, W - 2 * Pad - 50 - 42 - 16, 4);
                using (var track = new SolidBrush(Color.FromArgb(52, 54, 63))) g.FillRectangle(track, bar);
                using (var tick = new SolidBrush(Ui.Edge)) g.FillRectangle(tick, bar.X + bar.Width / 2, mid - 4, 1, 8);
                if (st.MixGame >= 0) using (var mark = new SolidBrush(even ? Color.White : Ui.Amber)) g.FillRectangle(mark, bar.X + (int)Math.Round(pos * (bar.Width - 3)), mid - 5, 3, 10);
            }
            else
            {
                bool muted = ch < st.VolMuted.Length && st.VolMuted[ch];
                name = Sonar.Names[ch]; val = muted ? "Muted" : st.Vol[ch] + "%";
                if (muted || (st.MixOff && ch < 6)) nameC = valC = Ui.Dim;
            }
            Ui.Text(g, name, Ui.F9, nameC, Pad + 2, mid - Ui.Measure(g, name, Ui.F9).Height / 2);
            Size vs = Ui.Measure(g, val, Ui.F9);
            Ui.Text(g, val, Ui.F9, valC, right - vs.Width, mid - vs.Height / 2);
        }
        using (var line = new Pen(Color.FromArgb(44, 46, 54)))
        {
            g.DrawLine(line, Pad, sep1, W - Pad - 1, sep1);
            g.DrawLine(line, Pad, sep2, W - Pad - 1, sep2);
            if (audio.Count > 0) g.DrawLine(line, Pad, sep3, W - Pad - 1, sep3);
        }
        Size titleSize = Ui.Measure(g, "Switchboard", Ui.F9b);
        Ui.Text(g, "Switchboard", Ui.F9b, Color.White, Pad + 2, HeadY + (HeadH - titleSize.Height) / 2);
        Size autoSize = Ui.Measure(g, "Auto-switch", Ui.F9);
        Ui.Text(g, "Auto-switch", Ui.F9, st.Paused ? Ui.Dim : Color.White, Pad + 2, autoY + (AutoH - autoSize.Height) / 2);
        Ui.Text(g, "Widget", Ui.F9, st.WidgetOn ? Color.White : Ui.Dim, Pad + 2, widY + (AutoH - autoSize.Height) / 2);
    }
}

// The status widget: a small pane that stays on top of other windows and shows things - the mode, and each device's battery with
// a little detail. It never takes the focus. Drag it to move it, double-click for the main window, right-click to hide it.
// Beside the devices it can show the headset's ChatMix dial and Sonar's levels. A level is the one thing that can be changed here:
// click it, then turn the mouse wheel; it lets go again after a few seconds or when the mouse leaves.
// Two layouts, chosen on the Settings page: "card" has a row per device like the tray panel, "rings" a ring per device.
class StatusWidget : Form
{
    // With the mode line and three devices the card is 96 pixels high, the height of NZXT CAM's mini mode, to sit beside it.
    const int Pad = 12, RowH = 21, HeadH = 20, Ring = 52, TileGap = 12, MaxTile = 110, AudGap = 11, AudW = 150;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    delegate bool EnumProc(IntPtr hwnd, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    List<Rectangle> others = new List<Rectangle>();   // the other windows on screen when a drag began, to snap to
    ToolStripMenuItem lockItem, snapItem, topItem;
    HubActions a;
    Config cfg = new Config();
    HubStatus st = new HubStatus();
    List<DeviceInfo> shown = new List<DeviceInfo>();
    ContextMenuStrip menu = new ContextMenuStrip();
    bool dragging, moved; Point grab;
    int tileW;
    List<int> audio = new List<int>();   // the audio rows: 0 = the ChatMix dial, 1-7 = a level (Sonar.Names order, plus one), 20 = the note that GG is not running, 21 = the output device
    bool headOut;                         // the output device is named in the heading line, beside "Audio"
    bool HasAudio { get { return audio.Count > 0 || headOut; } }
    int mainW;                            // the width of the part with the mode and the devices; the audio rows follow it
    int armed = -1, downRow = -1, menuCh = -1;   // the channel the wheel changes, the row a click began on, the channel the menu is for
    Timer disarm = new Timer();
    ToolStripMenuItem muteItem; ToolStripSeparator muteSep = new ToolStripSeparator();
    MenuShield shield;
    ContextMenuStrip outMenu = new ContextMenuStrip(); bool downOut;   // the output devices to choose from, and whether a click began on the device's name

    public StatusWidget(HubActions a)
    {
        this.a = a;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Ui.Bg; ForeColor = Color.White; Font = Ui.F9; DoubleBuffered = true;
        muteItem = new ToolStripMenuItem("Mute", null, delegate { if (menuCh >= 0 && a.ToggleMute != null) a.ToggleMute(menuCh); });
        menu.Items.Add(muteItem); menu.Items.Add(muteSep);
        disarm.Interval = 4000; disarm.Tick += delegate { Disarm(); };
        menu.ShowCheckMargin = false; menu.ShowImageMargin = false;
        outMenu.ShowCheckMargin = false; outMenu.ShowImageMargin = false;   // the tick is drawn at the right, as in the other menus
        shield = new MenuShield(this, menu, outMenu);
        menu.Items.Add("Open Switchboard", null, delegate { a.OpenWindow(0); });
        menu.Items.Add("Widget settings", null, delegate { a.OpenWindow(3); });
        topItem = new ToolStripMenuItem("Always on top", null, delegate { if (a.ToggleWidgetTop != null) a.ToggleWidgetTop(); });
        menu.Items.Add(topItem);
        lockItem = new ToolStripMenuItem("Lock position", null, delegate { a.ToggleWidgetLock(); });
        menu.Items.Add(lockItem);
        snapItem = new ToolStripMenuItem("Snap to edges", null, delegate { a.ToggleWidgetSnap(); });
        menu.Items.Add(snapItem);
        menu.Items.Add("Hide widget", null, delegate { a.ToggleWidget(); });
        menu.Opening += delegate { lockItem.Checked = cfg.WidgetLock; snapItem.Checked = cfg.WidgetSnap; topItem.Checked = cfg.WidgetOnTop; };
    }

    // The visible windows of other programs, by the frame as it is drawn.
    void FindWindows()
    {
        others.Clear(); IntPtr me = Handle;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            RECT r; int cloaked;
            if (h == me || !IsWindowVisible(h) || IsIconic(h)) return true;
            if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;   // hidden by Windows (another desktop, a suspended app)
            if (DwmGetWindowAttribute(h, 9, out r, 16) != 0 || r.R - r.L < 40 || r.B - r.T < 20) return true;
            others.Add(Rectangle.FromLTRB(r.L, r.T, r.R, r.B));
            return true;
        }, IntPtr.Zero);
    }

    // Where a drag to p ends up: within a few pixels of an edge of the screen (or of its area clear of the taskbar) it sits on that edge,
    // and beside another window it lines up with that window's edges or sits against them.
    Point Snap(Point p)
    {
        const int Near = 10;
        int w = Width, h = Height, bestX = Near + 1, bestY = Near + 1, x = p.X, y = p.Y;
        Screen sc = Screen.FromRectangle(new Rectangle(p, Size));
        var rects = new List<Rectangle>(others); rects.Insert(0, sc.Bounds); rects.Insert(0, sc.WorkingArea);
        for (int i = 0; i < rects.Count; i++)
        {
            Rectangle r = rects[i]; bool screen = i < 2;
            bool besideV = screen || (p.Y < r.Bottom + Near && p.Y + h > r.Top - Near), besideH = screen || (p.X < r.Right + Near && p.X + w > r.Left - Near);
            int[] xs = screen ? new int[] { r.Left, r.Right - w } : new int[] { r.Left, r.Right - w, r.Left - w, r.Right };
            int[] ys = screen ? new int[] { r.Top, r.Bottom - h } : new int[] { r.Top, r.Bottom - h, r.Top - h, r.Bottom };
            if (besideV) foreach (int c in xs) if (Math.Abs(c - p.X) < bestX) { bestX = Math.Abs(c - p.X); x = c; }
            if (besideH) foreach (int c in ys) if (Math.Abs(c - p.Y) < bestY) { bestY = Math.Abs(c - p.Y); y = c; }
        }
        return new Point(x, y);
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    // Tool window (not in Alt+Tab) and never activated: a click on it does not take the focus from a game. Above other windows while TopMost is set.
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000; return cp; } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.RoundCorners(this); }
    protected override void Dispose(bool disposing) { if (disposing) { shield.Remove(); menu.Dispose(); outMenu.Dispose(); disarm.Dispose(); } base.Dispose(disposing); }

    int AudioTop() { return (Rings ? 6 : 4) + (cfg.WidgetMode ? HeadH + 5 : 0); }
    int AudioRowAt(Point p)
    {
        if (audio.Count == 0 || p.X < mainW || p.Y < AudioTop()) return -1;
        int i = (p.Y - AudioTop()) / RowH;
        return i < audio.Count ? i : -1;
    }
    bool IsLevel(int row) { return row >= 0 && row < audio.Count && audio[row] > 0 && audio[row] <= 7; }
    // Whether p is on the output device's name: the heading line of the audio part, or the row it has when there is no heading.
    bool OutputAt(Point p)
    {
        if (headOut) return p.X >= mainW && p.Y < AudioTop();
        int row = AudioRowAt(p);
        return row >= 0 && audio[row] == 21;
    }
    void ShowOutputMenu()
    {
        if (a.OutputDevices == null) return;
        outMenu.Items.Clear();
        foreach (Tuple<string, string, bool> d in a.OutputDevices())
        {
            string id = d.Item1;
            var item = new ToolStripMenuItem(d.Item2, null, delegate { a.SetOutput(id); });
            item.Checked = d.Item3; outMenu.Items.Add(item);
        }
        if (outMenu.Items.Count == 0) return;
        SetForegroundWindow(Handle);   // so that the menu closes on a click elsewhere
        outMenu.Show(Cursor.Position);
    }
    void Disarm() { disarm.Stop(); if (armed >= 0) { armed = -1; Invalidate(); } }

    bool Rings { get { return cfg.WidgetLayout == "rings"; } }
    static bool Known(DeviceInfo d) { return d.Percent >= 0 && d.Percent <= 100; }

    // "About 3 days  ·  1.2% a day" on the Devices page becomes "3 days left" here; no figure, no text.
    static string TimeLeft(DeviceInfo d)
    {
        foreach (KeyValuePair<string, string> l in d.Lines)
            if (l.Key == "Time left" && l.Value.StartsWith("About "))
            {
                string v = l.Value.Substring(6); int dot = v.IndexOf("  ");
                return (dot > 0 ? v.Substring(0, dot) : v) + " left";
            }
        return "";
    }

    // The details chosen in the settings, for one device: profile or slot, any state worth saying, time left.
    // A device with no battery reading always says why. With one set, only the most telling detail is given (the rings have room for one).
    string Detail(DeviceInfo d, bool one)
    {
        bool known = Known(d);
        if (d.StateKind == 3) return d.State;   // something to put right: said alone, in place of the usual details
        string profile = (cfg.WidgetDetails & 1) != 0 ? d.Short : "";
        string state = !known || ((cfg.WidgetDetails & 2) != 0 && d.State != "Connected" && d.Multi == null) ? d.State : "";   // AirPods: in the ear or not is the audio side's row
        string left = (cfg.WidgetDetails & 4) != 0 && known && !d.Charging ? TimeLeft(d) : "";
        if (one) return state.Length > 0 ? state : profile.Length > 0 ? profile : left;
        var parts = new List<string>();
        foreach (string p in new string[] { profile, state, left }) if (p.Length > 0) parts.Add(p);
        return string.Join("  ·  ", parts.ToArray());
    }

    string ModeNote() { return st.Paused ? "Auto-switch off" : st.Game; }
    int ModeLineWidth()
    {
        string note = ModeNote();
        return TextRenderer.MeasureText("Mode", Ui.F9).Width + 8 + TextRenderer.MeasureText(st.ModeTitle, Ui.F9b).Width + (note.Length > 0 ? 16 + TextRenderer.MeasureText(note, Ui.F85).Width : 0);
    }

    // The settings and readings to show. Sized to what they need, and kept where it was dragged to (bottom right until then), on the screen.
    public void Apply(Config c, HubStatus s)
    {
        cfg = c; st = s;
        shown.Clear();
        foreach (int i in c.DeviceOrder()) if (i < s.Devices.Length && s.Devices[i].Present) shown.Add(s.Devices[i]);
        if (TopMost != c.WidgetOnTop) TopMost = c.WidgetOnTop;
        double solid = c.WidgetOpacity / 100.0;
        if (Math.Abs(Opacity - solid) > 0.001) Opacity = solid;

        int head = c.WidgetMode ? HeadH + 5 : 0, w, h;
        if (Rings)
        {
            tileW = 60;
            foreach (DeviceInfo d in shown)
                tileW = Math.Max(tileW, Math.Max(TextRenderer.MeasureText(d.Title, Ui.F9).Width, TextRenderer.MeasureText(Detail(d, true), Ui.F85).Width));
            tileW = Math.Min(tileW, MaxTile);
            w = 2 * Pad + shown.Count * tileW + Math.Max(0, shown.Count - 1) * TileGap;
            h = 6 + head + (shown.Count > 0 ? 4 + Ring + 4 + 17 + 16 : 0) + 8;
        }
        else
        {
            w = 200;
            foreach (DeviceInfo d in shown)
            {
                string sub = Detail(d, false);
                int text = TextRenderer.MeasureText(d.Title, Ui.F9).Width + (sub.Length > 0 ? 8 + TextRenderer.MeasureText(sub, Ui.F85).Width : 0);
                w = Math.Max(w, Pad + text + (Known(d) ? 14 + 40 + 40 : 0) + Pad);
            }
            w = Math.Min(w, 340);
            h = 4 + head + shown.Count * RowH + 4;
        }
        if (c.WidgetMode) w = Math.Max(w, 2 * Pad + ModeLineWidth());
        audio.Clear();
        HubStatus.AudioRows(c, s, audio);
        // The output device goes beside the heading while there is one (the mode line), and has a row of its own otherwise.
        bool hasOut = (c.WidgetAudio & 128) != 0 && s.Output.Length > 0;
        headOut = hasOut && c.WidgetMode;
        if (hasOut && !headOut) audio.Insert(0, 21);
        if (HubStatus.GgNote(c, s)) audio.Add(20);   // levels are wanted and cannot be had: say why, so that GG gets started again
        if (armed >= 0 && !audio.Contains(armed + 1)) Disarm();
        if (!c.WidgetMode && shown.Count == 0 && !HasAudio) { w = 200; h = 38; }   // nothing chosen, or nothing found: a line saying so
        mainW = w;
        if (HasAudio) { w += AudGap + AudW + Pad; h = Math.Max(h, (Rings ? 6 : 4) + head + audio.Count * RowH + 4); }
        if (ClientSize != new Size(w, h)) ClientSize = new Size(w, h);
        if (!dragging)
        {
            Rectangle pw = Screen.PrimaryScreen.WorkingArea;
            Point want = c.WidgetX == int.MinValue ? new Point(pw.Right - 16 - Width, pw.Bottom - 16 - Height) : new Point(c.WidgetX, c.WidgetY);
            Rectangle wa = Screen.FromPoint(want).WorkingArea;
            want.X = Math.Max(wa.Left, Math.Min(want.X, wa.Right - Width)); want.Y = Math.Max(wa.Top, Math.Min(want.Y, wa.Bottom - Height));
            if (Location != want) Location = want;
        }
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) { downRow = AudioRowAt(e.Location); downOut = OutputAt(e.Location); }
        if (e.Button == MouseButtons.Left && !cfg.WidgetLock) { dragging = true; moved = false; grab = e.Location; if (cfg.WidgetSnap) FindWindows(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Disarm(); }
    // With a level clicked: a notch of the wheel is five percent.
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (armed < 0 || armed >= st.Vol.Length || st.Vol[armed] < 0 || e.Delta == 0 || a.SetVolume == null) return;
        disarm.Stop(); disarm.Start();
        a.SetVolume(armed, Math.Max(0, Math.Min(100, (st.Vol[armed] + 2) / 5 * 5 + (e.Delta > 0 ? 5 : -5))));
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button == MouseButtons.None) Cursor = IsLevel(AudioRowAt(e.Location)) || OutputAt(e.Location) ? Cursors.Hand : Cursors.Default;
        if (!dragging || e.Button != MouseButtons.Left || (!moved && Math.Abs(e.X - grab.X) < 3 && Math.Abs(e.Y - grab.Y) < 3)) return;
        Point p = Cursor.Position; moved = true;
        p = new Point(p.X - grab.X, p.Y - grab.Y);
        Location = cfg.WidgetSnap ? Snap(p) : p;
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            bool wasDrag = dragging && moved; int row = downRow;
            dragging = false; downRow = -1;
            if (wasDrag)
            {
                cfg.WidgetX = Left; cfg.WidgetY = Top;
                try { Config.SaveSetting(a.ConfigPath, "widget_pos", Left + ", " + Top); } catch { }
            }
            else if (downOut && OutputAt(e.Location)) ShowOutputMenu();   // a click on the output device: the others to choose from
            else if (IsLevel(row) && AudioRowAt(e.Location) == row)   // a click on a level: the wheel changes it now, or no longer
            {
                if (armed == audio[row] - 1) Disarm();
                else { armed = audio[row] - 1; disarm.Stop(); disarm.Start(); Invalidate(); }
            }
        }
        else if (e.Button == MouseButtons.Right)
        {
            int row = AudioRowAt(e.Location);
            menuCh = IsLevel(row) ? audio[row] - 1 : -1;
            muteItem.Visible = muteSep.Visible = menuCh >= 0;
            if (menuCh >= 0) muteItem.Text = (menuCh < st.VolMuted.Length && st.VolMuted[menuCh] ? "Unmute " : "Mute ") + Sonar.Names[menuCh];
            SetForegroundWindow(Handle);   // so that the menu closes on a click elsewhere
            menu.Show(Cursor.Position);
        }
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); if (e.Button == MouseButtons.Left) { dragging = false; a.OpenWindow(0); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        int W = mainW, y = Rings ? 6 : 4;
        if (HasAudio) PaintAudio(g);
        if (!cfg.WidgetMode && shown.Count == 0 && HasAudio) return;
        if (!cfg.WidgetMode && shown.Count == 0) { Ui.Text(g, "Nothing to show", Ui.F9, Ui.Dim, Pad, (ClientSize.Height - Ui.Measure(g, "X", Ui.F9).Height) / 2); return; }
        if (cfg.WidgetMode)
        {
            Size ms = Ui.Measure(g, "Mode", Ui.F9);
            int ty = y + (HeadH - ms.Height) / 2;
            Ui.Text(g, "Mode", Ui.F9, Ui.Dim, Pad, ty);
            Ui.Text(g, st.ModeTitle, Ui.F9b, Color.White, Pad + ms.Width + 8, ty);
            string note = ModeNote();
            if (note.Length > 0) { Size ns = Ui.Measure(g, note, Ui.F85); Ui.Text(g, note, Ui.F85, Ui.Dim, W - Pad - ns.Width, y + (HeadH - ns.Height) / 2); }
            y += HeadH + 1;
            if (shown.Count > 0) using (var line = new Pen(Color.FromArgb(44, 46, 54))) g.DrawLine(line, Pad, y, W - Pad - 1, y);
            y += 4;
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Rings) PaintRings(g, W, y); else PaintRows(g, W, y);
    }

    // To the right of the devices, a row each: the ChatMix dial as a mark on a line from game to chat (amber when it is off centre),
    // then Sonar's levels. The level the wheel is changing is lit and has a knob.
    void PaintAudio(Graphics g)
    {
        int x0 = mainW + AudGap, right = x0 + AudW, top = AudioTop();
        Color soft = Color.FromArgb(225, 225, 230), blue = Color.FromArgb(100, 160, 240);
        using (var line = new Pen(Color.FromArgb(44, 46, 54))) g.DrawLine(line, mainW - 1, 8, mainW - 1, ClientSize.Height - 9);
        const TextFormatFlags Cut = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        if (cfg.WidgetMode)
        {
            Size hs = Ui.Measure(g, "Audio", Ui.F9); int hy = Rings ? 6 : 4;
            Ui.Text(g, "Audio", Ui.F9, Ui.Dim, x0, hy + (HeadH - hs.Height) / 2);
            if (audio.Count > 0) using (var line = new Pen(Color.FromArgb(44, 46, 54))) g.DrawLine(line, x0, hy + HeadH + 1, right - 1, hy + HeadH + 1);   // as under the mode
            if (headOut) TextRenderer.DrawText(g, st.Output, Ui.F9b, new Rectangle(x0 + hs.Width + 8, hy + (HeadH - hs.Height) / 2, AudW - hs.Width - 8, hs.Height + 2), Color.White, Cut);   // on the mode's line, as the mode's name is
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < audio.Count; i++)
        {
            int rowY = top + i * RowH, mid = rowY + RowH / 2, ch = audio[i] - 1;
            if (ch == 20)
            {
                Size os = Ui.Measure(g, "Audio", Ui.F9);
                Ui.Text(g, "Audio", Ui.F9, Ui.Dim, x0, mid - os.Height / 2);
                TextRenderer.DrawText(g, st.Output, Ui.F9b, new Rectangle(x0 + os.Width + 8, mid - os.Height / 2, AudW - os.Width - 8, os.Height + 2), Color.White, Cut);
                continue;
            }
            if (ch == 19) { Ui.Text(g, "SteelSeries GG is not running", Ui.F9, Ui.Amber, x0, mid - Ui.Measure(g, "X", Ui.F9).Height / 2); continue; }
            if (ch == 30)   // the AirPods' buds: "L" and "R" with a dot each, starting where the levels' bars start
            {
                Ui.Text(g, "In ear", Ui.F9, Color.White, x0, mid - Ui.Measure(g, "In ear", Ui.F9).Height / 2);
                Color green = Hub.LevelColor(100, false);
                int dx = right - 40 - 56;
                for (int k = 0; k < 2; k++)   // solid green in the ear, a green outline out of it, a grey outline while it is not reporting (shut in the case)
                {
                    int state = st.PodsState != null && k < st.PodsState.Length ? st.PodsState[k] : 0;
                    string letter = k == 0 ? "L" : "R"; Size ls = Ui.Measure(g, letter, Ui.F9);
                    Ui.Text(g, letter, Ui.F9, state == 0 ? Ui.Dim : soft, dx, mid - ls.Height / 2);
                    var dot = new RectangleF(dx + ls.Width + 5, mid - 4f, 8f, 8f);
                    if (state == 2) using (var b = new SolidBrush(green)) g.FillEllipse(b, dot);
                    else using (var pen = new Pen(state == 0 ? Color.FromArgb(96, 100, 112) : green, 1.5f)) g.DrawEllipse(pen, dot.X + 0.75f, dot.Y + 0.75f, 6.5f, 6.5f);
                    dx += ls.Width + 5 + 8 + 14;
                }
                continue;
            }
            var bar = new Rectangle(right - 40 - 56, mid - 2, 56, 4);
            string name, val; Color nameC = Color.White, valC = soft;
            if (ch == armed && ch >= 0) using (GraphicsPath gp = Ui.RoundRect(new Rectangle(x0 - 6, rowY + 1, AudW + 12, RowH - 2), 4)) using (var b = new SolidBrush(Color.FromArgb(46, 48, 57))) g.FillPath(b, gp);
            using (GraphicsPath gp = Ui.RoundRect(bar, 2)) using (var track = new SolidBrush(Color.FromArgb(52, 54, 63))) g.FillPath(track, gp);
            if (ch < 0)
            {
                double pos = 0.5 + (st.MixChat - st.MixGame) / 200.0;   // 0 = all game, 1 = all chat
                bool even = Math.Abs(pos - 0.5) <= 0.03;
                name = "ChatMix"; val = even ? "" : pos < 0.5 ? "Game" : "Chat";
                if (st.MixGame < 0) { val = "Off"; nameC = valC = Ui.Dim; } else if (!even) nameC = valC = Ui.Amber; else valC = Ui.Dim;
                g.SmoothingMode = SmoothingMode.None;
                using (var tick = new SolidBrush(Ui.Edge)) g.FillRectangle(tick, bar.X + bar.Width / 2, mid - 4, 1, 8);
                if (st.MixGame >= 0) using (var mark = new SolidBrush(even ? Color.White : Ui.Amber)) g.FillRectangle(mark, bar.X + (int)Math.Round(pos * (bar.Width - 3)), mid - 5, 3, 10);
                g.SmoothingMode = SmoothingMode.AntiAlias;
            }
            else
            {
                bool muted = ch < st.VolMuted.Length && st.VolMuted[ch]; int pct = st.Vol[ch];
                name = Sonar.Names[ch]; val = muted ? "Muted" : pct + "%";
                bool off = st.MixOff && ch < 6;   // Sonar's level, with the headset off
                if (muted || off) { nameC = Ui.Dim; valC = Ui.Dim; }
                int fillW = pct <= 0 ? 0 : Math.Max(4, bar.Width * pct / 100);
                if (fillW > 0) using (GraphicsPath gp = Ui.RoundRect(new Rectangle(bar.X, bar.Y, fillW, bar.Height), 2)) using (var fill = new SolidBrush(muted || off ? Color.FromArgb(96, 100, 112) : blue)) g.FillPath(fill, gp);
                if (ch == armed) g.FillEllipse(Brushes.White, bar.X + Math.Max(0, Math.Min(bar.Width - 8, fillW - 4)), mid - 4, 8, 8);
            }
            Ui.Text(g, name, Ui.F9, nameC, x0, mid - Ui.Measure(g, name, Ui.F9).Height / 2);
            Size vs = Ui.Measure(g, val, Ui.F9);
            Ui.Text(g, val, Ui.F9, valC, right - vs.Width, mid - vs.Height / 2);
        }
        g.SmoothingMode = SmoothingMode.None;
    }

    // As in the tray panel: name, details, a slim bar and the percentage.
    void PaintRows(Graphics g, int W, int top)
    {
        for (int i = 0; i < shown.Count; i++)
        {
            DeviceInfo d = shown[i]; int rowY = top + i * RowH, mid = rowY + RowH / 2, right = W - Pad;
            bool known = Known(d);
            Size nameSize = Ui.Measure(g, d.Title, Ui.F9);
            Ui.Text(g, d.Title, Ui.F9, Color.White, Pad, mid - nameSize.Height / 2);
            string sub = Detail(d, false);
            int subX = Pad + nameSize.Width + 8, subRight = known ? right - 40 - 40 - 10 : right;
            if (sub.Length > 0 && subRight > subX) TextRenderer.DrawText(g, sub, Ui.F85, new Rectangle(subX, rowY, subRight - subX, RowH), d.StateKind == 3 ? Ui.Amber : Ui.Dim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            if (!known) continue;
            string pct = d.Percent + "%";
            Size ps = Ui.Measure(g, pct, Ui.F9);
            Ui.Text(g, pct, Ui.F9, d.Grey ? Ui.Dim : d.Percent <= 20 ? Hub.LevelColor(d.Percent, false) : Color.FromArgb(225, 225, 230), right - ps.Width, mid - ps.Height / 2);
            var bar = new Rectangle(right - 40 - 40, mid - 2, 40, 4);
            int fillW = Math.Max(4, bar.Width * d.Percent / 100);
            using (GraphicsPath gp = Ui.RoundRect(bar, 2)) using (var track = new SolidBrush(Color.FromArgb(52, 54, 63))) g.FillPath(track, gp);
            using (GraphicsPath gp = Ui.RoundRect(new Rectangle(bar.X, bar.Y, fillW, bar.Height), 2)) using (var fill = new SolidBrush(Hub.LevelColor(d.Percent, d.Grey))) g.FillPath(fill, gp);
            if (d.Charging) using (GraphicsPath gp = Ui.RoundRect(new Rectangle(Math.Min(bar.X + fillW - 2, bar.Right - 6), bar.Y, 6, bar.Height), 2)) g.FillPath(Brushes.White, gp);
        }
    }

    // A ring per device, as on the Devices page: the level in its colour with the figure inside, a white cap while charging,
    // then the name and one detail under it.
    void PaintRings(Graphics g, int W, int top)
    {
        const float Thick = 5f, Cap = 20f;
        const TextFormatFlags Centre = TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        int x = (W - shown.Count * tileW - Math.Max(0, shown.Count - 1) * TileGap) / 2;
        foreach (DeviceInfo d in shown)
        {
            bool known = Known(d);
            var arc = new RectangleF(x + (tileW - Ring) / 2 + Thick / 2, top + 4 + Thick / 2, Ring - Thick, Ring - Thick);
            using (var track = new Pen(Ui.Edge, Thick)) g.DrawEllipse(track, arc);
            if (known)
            {
                float sweep = Math.Max(8f, 360f * d.Percent / 100f);
                using (var pen = new Pen(Hub.LevelColor(d.Percent, d.Grey), Thick)) g.DrawArc(pen, arc, -90f, sweep);
                if (d.Charging) using (var cap = new Pen(Color.White, Thick)) g.DrawArc(cap, arc, -90f + Math.Min(sweep, 360f - Cap) - 2f, Cap + 2f);
            }
            string text = known ? d.Percent + "%" : "–";
            Size sz = Ui.Measure(g, text, Ui.F9b);
            Color figure = !known || d.Grey ? Ui.Dim : d.Percent <= 20 ? Hub.LevelColor(d.Percent, false) : Color.White;
            Ui.Text(g, text, Ui.F9b, figure, x + (tileW - sz.Width) / 2 + 1, top + 4 + (Ring - sz.Height) / 2);
            int ty = top + 4 + Ring + 4;
            TextRenderer.DrawText(g, d.Title, Ui.F9, new Rectangle(x, ty, tileW, 17), Color.White, Centre);
            TextRenderer.DrawText(g, Detail(d, true), Ui.F85, new Rectangle(x, ty + 17, tileW, 16), Ui.Dim, Centre);
            x += tileW + TileGap;
        }
    }
}

// One device as the window shows it. Percent is -1 when there is no reading to draw.
class DeviceInfo
{
    public bool Present = true;      // false: nothing of it was found (no receiver, dongle or cable)
    public string Title = "", Sub = "", State = "";
    public string Short = "";         // the profile or slot in effect, for the tray panel
    public int StateKind;            // 0 = neutral, 1 = good, 2 = charging, 3 = problem
    public int Percent = -1;
    public bool Charging, Grey;      // Grey: an old reading (asleep or off)
    public int[] Multi;              // a device of several batteries (AirPods: left, right, case), each a percent or -1; null for the rest
    public bool[] MultiCharging, MultiGrey;   // MultiGrey: a level remembered from earlier, not a current reading
    public int HistoryId = -1;       // whose battery history the card opens, when that is not the card's own place on the page
    public List<KeyValuePair<string, string>> Lines = new List<KeyValuePair<string, string>>();
    public void Add(string label, string value) { Lines.Add(new KeyValuePair<string, string>(label, value)); }
}

// What the tray app knows right now, handed to the window whenever the tray icon is refreshed.
class HubStatus
{
    public int CurMode = -1;
    public string ModeTitle = "?", Why = "";
    public string Game = "";          // the listed game holding the mode, "" when none is
    public bool Paused, WidgetOn;
    public int MixGame = -1, MixChat = -1;                             // the headset's ChatMix dial: game and chat level, each 0-100, both 100 at its centre; -1 = not known
    public string OutputFull = "";                                     // the output device's name in Windows, "" when not known
    public HubStatus Copy() { return (HubStatus)MemberwiseClone(); }   // shallow
    public string Output = "";                                         // the device the sound comes out of, "" when not known or not wanted
    // The audio rows to show, in the order set: 0 = the ChatMix dial, 1-7 = a level (Sonar.Names order, plus one). Only what there is a reading for.
    public static void AudioRows(Config c, HubStatus s, List<int> rows)
    {
        foreach (int bit in c.AudioOrderFor(s.OutputFull))
        {
            if (bit == 0) { if ((s.MixGame >= 0 && s.MixChat >= 0) || s.MixOff) rows.Add(0); continue; }
            if (bit >= 9) { if (bit == 9 && s.PodsState != null) rows.Add(31); continue; }   // 31: which of the AirPods' buds are in an ear
            int level = bit == 8 ? 6 : bit - 1;
            if (level < s.Vol.Length && s.Vol[level] >= 0) rows.Add(level + 1);
        }
    }
    // Whether Sonar's levels are wanted just now, so that it is worth saying when GG is not running.
    public static bool WantsSonar(Config c, HubStatus s) { return (c.AudioMaskFor(s.OutputFull) & 0x7E) != 0; }
    public bool MixOff;                                                // there is a headset, and it is switched off: its dial and Sonar's levels are shown greyed
    public bool GgDown;                                                // SteelSeries GG is not among the running programs
    // Whether to say that GG is not running: it is not, and Sonar is used somewhere; or Sonar is wanted just now and does not answer.
    public static bool GgNote(Config c, HubStatus s) { return c.NoteGg && ((s.GgDown && c.UsesSonar()) || (s.SonarDown && WantsSonar(c, s))); }
    public bool SonarDown;                                             // Sonar did not answer when last asked: GG is not running
    public int[] Vol = new int[0]; public bool[] VolMuted = new bool[0];   // the levels in Sonar.Names order (Sonar's channels, then Windows' volume): percent (-1 = not known) and muted
    public int[] Pods, PodsState;                           // AirPods connected to this PC: left, right and case, percent or -1; null when there are none
    public double PulseSeconds = 3;
    public string[] ModeNames = new string[0];
    public DeviceInfo[] Devices = new DeviceInfo[0];
}

// What the window and the tray panel can ask the tray app to do.
class HubActions
{
    public Action<int> OpenWindow;              // page: 0 devices, 1 games, 2 modes, 3 widget, 4 settings
    public Action Exit;
    public string ConfigPath;
    public Func<Config> Cfg;
    public Action<int> SetMode;                 // mode index
    public Action TogglePause;
    public Action ToggleWidget;                 // shows or hides the status widget
    public Action ToggleWidgetLock;             // locks the status widget where it is, or frees it
    public Action ToggleWidgetSnap;             // turns its snapping to edges on or off
    public Action ToggleWidgetTop;              // keeps it above other windows, or no longer
    public Action<int, int> SetVolume;          // level (Sonar.Names order: Sonar's channels, then Windows' volume), percent
    public Action<int> ToggleMute;              // Sonar channel
    public Func<List<Tuple<string, string, bool>>> OutputDevices;   // Windows' output devices: id, what to call it, whether it is the default one
    public Action<string> SetOutput;            // makes the device with that id the default one
    public Action<string, int> SetGame;         // program name, mode number (1 = first mode; 0 removes the game)
    public Func<List<string>> RunningPrograms;  // windowed programs that could be added as games
    public Func<bool> CanLock, CanLight, GetAutoStart;
    public Action<int> PreviewLight;                   // puts the backlight at 0 = off or 1-100 percent now, to show what a setting looks like
    public Func<int, bool> NameFromKeyboard;
    public Func<int, bool> SlotInUse;                  // false when the mouse has that slot switched off
    public Func<int, string> KbDetail, MouseDetail;   // what keyboard profile 1-3 / mouse slot 1-5 is set to, "" when not known
    public Func<int, string> MouseName;                // mouse slot 1-5's name from the mouse, or "Slot N"
    public Action<bool> SetAutoStart;
    public Func<bool> GetAirPodsPause;          // AirPods: pause when a bud is taken out, resume when it is back
    public Action<bool> SetAirPodsPause;
    public Func<bool> GetAirPodsOutput;         // AirPods: make them the output device when they connect
    public Action<bool> SetAirPodsOutput;
    public Action SettingsSaved;
    public Func<int, int, BatteryReport> History;      // device (0 keyboard, 1 mouse, 2 headset), days back (0 = all of it)
}

class MainWindow : Form
{
    public const int W = Ui.RowW + 24, NavH = 46, PageH = 668;
    static readonly string[] PageNames = { "Devices", "Games", "Modes", "Widget", "Settings" };

    Panel nav = new Panel();
    Button[] navButtons = new Button[PageNames.Length];
    Control[] pages = new Control[PageNames.Length];
    HomePage home; GamesPage games; SettingsPage modesPage, widgetPage, settings; HistoryPage history;
    int page = -1;

    public MainWindow(HubActions a, HubStatus status, int startPage)
    {
        Text = "Switchboard"; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.Manual;   // placed in OnLoad
        BackColor = Ui.Bg; ForeColor = Color.White; Font = Ui.F9;
        int pageH = Math.Min(PageH, WorkArea().Height * 85 / 100 - NavH - (Height - ClientSize.Height));
        ClientSize = new Size(W, NavH + pageH);

        nav.SetBounds(0, 0, W, NavH); nav.BackColor = Ui.Bg;
        nav.Paint += delegate(object s, PaintEventArgs e)
        {
            using (var line = new Pen(Ui.Hover)) e.Graphics.DrawLine(line, 0, NavH - 1, W, NavH - 1);
            if (page >= 0) using (var on = new SolidBrush(Ui.Accent)) e.Graphics.FillRectangle(on, navButtons[page].Left + 10, NavH - 3, navButtons[page].Width - 20, 3);
        };
        for (int i = 0; i < PageNames.Length; i++)
        {
            int idx = i;
            var b = new FlatBtn(); b.Text = PageNames[i]; b.BackColor = Ui.Bg; b.TabStop = false;
            b.FlatAppearance.MouseOverBackColor = Ui.FieldBg; b.FlatAppearance.MouseDownBackColor = Ui.FieldBg;
            b.Font = new Font("Segoe UI", 10f); b.SetBounds(8 + i * 96, 6, 92, NavH - 10);
            b.Click += delegate { ShowPage(idx); };
            navButtons[i] = b; nav.Controls.Add(b);
        }
        Controls.Add(nav);

        pages[0] = home = new HomePage(a);
        pages[1] = games = new GamesPage(a);
        // Saving one of these two rebuilds the other from the file: the Settings page lists the modes by name.
        pages[2] = modesPage = new SettingsPage(a, 1, delegate { ConfigChanged(false); settings.Rebuild(); });
        pages[3] = widgetPage = new SettingsPage(a, 2, delegate { ConfigChanged(false); });
        pages[4] = settings = new SettingsPage(a, 0, delegate { ConfigChanged(false); modesPage.Rebuild(); });
        foreach (Control p in pages) { p.SetBounds(0, NavH, W, pageH); p.Visible = false; Controls.Add(p); }
        // A device's battery history takes the Devices page's place until "Devices" is clicked, above or in the nav.
        history = new HistoryPage(a); history.SetBounds(0, NavH, W, pageH); history.Visible = false; Controls.Add(history);
        history.Back = delegate { history.Visible = false; home.Visible = true; };
        home.OpenHistory = delegate(int dev) { if (dev < home.DeviceCount) { history.ShowDevice(home.HistoryId(dev), home.DeviceTitle(dev)); history.Visible = true; home.Visible = false; } };
        SetStatus(status);
        ShowPage(startPage);
    }

    static Rectangle WorkArea() { return Screen.FromPoint(Cursor.Position).WorkingArea; }

    // Closed with changes not saved: ask whether to save them, drop them, or stay.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason != CloseReason.UserClosing) return;
        var unsaved = new List<int>();
        foreach (int i in new int[] { 4, 3, 2 }) if (((SettingsPage)pages[i]).Dirty) unsaved.Add(i);   // Settings before Modes: saving the modes carries the default mode over to a new name
        if (unsaved.Count == 0) return;
        string names = string.Join(" and ", unsaved.ConvertAll(delegate(int i) { return PageNames[i]; }).ToArray());
        int answer = Ui.Ask(this, "Unsaved changes", "The " + names + (unsaved.Count == 1 ? " page has" : " pages have") + " changes that are not saved.", "Save and close", "Discard", "Cancel");
        if (answer == 1) return;
        if (answer != 0) { e.Cancel = true; return; }
        foreach (int i in unsaved) if (!((SettingsPage)pages[i]).SaveNow(true)) { e.Cancel = true; ShowPage(i); return; }   // an entry needs fixing: stay, on that page
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Rectangle wa = WorkArea();   // the screen under the mouse, where the tray icon was clicked
        Location = new Point(wa.X + Math.Max(0, (wa.Width - Width) / 2), wa.Y + Math.Max(0, (wa.Height - Height) / 2));
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.DarkTitleBar(this); }

    public void ShowPage(int i)
    {
        if (i == page && !history.Visible) return;
        page = i;
        history.Visible = false;
        for (int k = 0; k < pages.Length; k++) { pages[k].Visible = k == i; navButtons[k].ForeColor = k == i ? Color.White : Ui.Dim; }
        if (i == 1) games.Reload();
        nav.Invalidate();
    }

    public void SetStatus(HubStatus s) { home.SetStatus(s); if (widgetPage != null) widgetPage.SetStatus(s); if (history != null && history.Visible) history.Reload(); }

    // The settings file changed (a game added from the tray menu, settings saved or reloaded). Deferred, because the
    // change may have come from one of the controls that is about to be rebuilt.
    public void ConfigChanged(bool settingsToo)
    {
        if (!IsHandleCreated || IsDisposed) return;
        BeginInvoke((MethodInvoker)delegate
        {
            if (IsDisposed) return;
            if (page == 1) games.Reload();
            if (settingsToo) foreach (SettingsPage p in new SettingsPage[] { modesPage, widgetPage, settings }) { if (p.Dirty) p.SyncToggles(); else p.Rebuild(); }   // a page with changes not yet saved keeps them
        });
    }
}

// Devices page: the mode in effect with buttons to switch, then one card per device.
class HomePage : Panel
{
    const int Pad = 16, CardH = 173, Gap = 12, Ring = 88;
    HubActions a;
    HubStatus st = new HubStatus();
    Segmented seg = new Segmented();
    ToggleSwitch pause;   // on = automatic switching on (not paused)
    Rectangle modeCard;
    System.Windows.Forms.Timer pulse = new System.Windows.Forms.Timer();
    int pulseStart, capAlpha = 255;

    public HomePage(HubActions a)
    {
        this.a = a; BackColor = Ui.Bg; DoubleBuffered = true; AutoScroll = true; Ui.DarkScroll(this);
        pause = new ToggleSwitch(); pause.BackColor = Ui.Card; pause.Size = new Size(30, 16);
        pause.Click += delegate { a.TogglePause(); };
        seg.BackColor = Ui.Card; seg.Track = Color.FromArgb(46, 47, 56); seg.Picked += delegate(int i) { a.SetMode(i); };
        Controls.Add(pause); Controls.Add(seg);
        pulse.Interval = 160;
        pulse.Tick += delegate
        {
            double phase = (Environment.TickCount - pulseStart) / (st.PulseSeconds * 1000.0) * 2 * Math.PI;
            capAlpha = (int)(255 * (0.3 + 0.7 * (0.5 + 0.5 * Math.Cos(phase))));
            for (int i = 0; i < st.Devices.Length; i++) if (st.Devices[i].Charging) Invalidate(Scrolled(RingRect(i)));
        };
    }

    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); UpdatePulse(); if (!Visible) SetHover(-1); }
    protected override void Dispose(bool disposing) { if (disposing) pulse.Dispose(); base.Dispose(disposing); }

    // A device card opens that device's battery history. Nothing marks this at rest; a card lights up under the mouse.
    public Action<int> OpenHistory;
    int hoverCard = -1;
    int CardAt(Point p)
    {
        for (int i = 0; i < st.Devices.Length; i++) if (Scrolled(CardRect(i)).Contains(p)) return i;
        return -1;
    }
    void SetHover(int i)
    {
        if (i == hoverCard) return;
        if (hoverCard >= 0 && hoverCard < st.Devices.Length) Invalidate(Scrolled(CardRect(hoverCard)));
        hoverCard = i; Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
        if (i >= 0) Invalidate(Scrolled(CardRect(i)));
    }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); SetHover(CardAt(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(-1); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        int i = CardAt(e.Location);
        if (e.Button == MouseButtons.Left && i >= 0 && OpenHistory != null) { SetHover(-1); OpenHistory(i); }
    }

    public int DeviceCount { get { return st.Devices.Length; } }
    public string DeviceTitle(int i) { return st.Devices[i].Title; }
    public int HistoryId(int i) { return st.Devices[i].HistoryId >= 0 ? st.Devices[i].HistoryId : i; }

    public void SetStatus(HubStatus s)
    {
        st = s;
        seg.SetItems(s.ModeNames, s.CurMode);
        pause.Checked = !s.Paused;
        Arrange();
        UpdatePulse();
        Invalidate();
    }

    void UpdatePulse()
    {
        bool want = Visible && st.PulseSeconds > 0 && Array.Exists(st.Devices, delegate(DeviceInfo d) { return d.Charging; });
        if (want && !pulse.Enabled) { pulseStart = Environment.TickCount; pulse.Start(); }
        else if (!want) { pulse.Stop(); capAlpha = 255; }
    }

    // The mode panel is one row: "Mode", the mode control (which shows the current mode, so there is no separate title) and the
    // auto-switch toggle. A line under it says which game is holding the mode, when one is.
    // The mode control grows by a row when there are many modes; the card and everything below make room.
    const int ModeLabelW = 46, AutoW = 124;   // room for the word "Mode", and for "Auto-switch" with its toggle
    void Arrange()
    {
        Point scroll = AutoScrollPosition;
        int bottom = 0;
        for (int pass = 0; pass < 2; pass++)   // second pass only if the content turned out to need a scroll bar, which narrows the cards
        {
            int cardW = MainWindow.W - 2 * Pad - (pass == 1 ? SystemInformation.VerticalScrollBarWidth : 0);
            // The mode control takes the width its modes need, up to the space between the label and the toggle.
            int segW = Math.Min(cardW - 28 - ModeLabelW - AutoW, Math.Max(2, Math.Min(4, st.ModeNames.Length)) * 116);
            seg.SetBounds(Pad + 14 + ModeLabelW, Pad + 12 + scroll.Y, segW, seg.HeightFor());
            modeCard = new Rectangle(Pad, Pad, cardW, 12 + seg.Height + (st.Why.Length > 0 ? 24 : 0) + 12);
            bottom = modeCard.Bottom + st.Devices.Length * (CardH + Gap) + Pad;
            if (bottom <= Height) break;
        }
        pause.Location = new Point(modeCard.Right - 14 - pause.Width, modeCard.Y + 12 + (seg.RowH - pause.Height) / 2 + scroll.Y);
        AutoScrollMinSize = new Size(0, bottom > Height ? bottom : 0);
    }

    Rectangle CardRect(int i) { return new Rectangle(modeCard.X, modeCard.Bottom + Gap + i * (CardH + Gap), modeCard.Width, CardH); }
    Rectangle RingRect(int i) { Rectangle c = CardRect(i); return new Rectangle(c.X + 18, c.Y + (CardH - Ring) / 2, Ring, Ring); }
    Rectangle Scrolled(Rectangle r) { r.Offset(0, AutoScrollPosition.Y); return r; }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.TranslateTransform(0, AutoScrollPosition.Y);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var card = new SolidBrush(Ui.Card))
        {
            using (GraphicsPath gp = Ui.RoundRect(modeCard, 10)) g.FillPath(card, gp);
            int rowY = modeCard.Y + 12;   // top of the row the label, the mode control and the toggle share
            Size modeSize = Ui.Measure(g, "Mode", Ui.F9);
            Ui.Text(g, "Mode", Ui.F9, Ui.Dim, modeCard.X + 16, rowY + (seg.RowH - modeSize.Height) / 2);
            // What the switch turns on and off, named beside it.
            string auto = "Auto-switch";
            Size autoSize = Ui.Measure(g, auto, Ui.F9);
            Ui.Text(g, auto, Ui.F9, st.Paused ? Ui.Dim : Color.White, modeCard.Right - 14 - pause.Width - 8 - autoSize.Width, rowY + (seg.RowH - autoSize.Height) / 2);
            if (st.Why.Length > 0) Ui.Text(g, st.Why, Ui.F85, Ui.Dim, modeCard.X + 16, modeCard.Bottom - 12 - 17);

            for (int i = 0; i < st.Devices.Length; i++)
            {
                DeviceInfo d = st.Devices[i]; Rectangle c = CardRect(i);
                using (GraphicsPath gp = Ui.RoundRect(c, 10)) if (i == hoverCard) using (var lit = new SolidBrush(Color.FromArgb(41, 42, 51))) g.FillPath(lit, gp); else g.FillPath(card, gp);
                if (d.Multi != null) DrawRings(g, RingRect(i), d); else DrawRing(g, RingRect(i), d);
                int tx = c.X + 126;
                Ui.Text(g, d.Title, Ui.F11b, Color.White, tx, c.Y + 13);
                Ui.Text(g, d.Sub, Ui.F85, Ui.Dim, tx, c.Y + 37);
                DrawPill(g, d, c.Right - 14, c.Y + 15);
                for (int k = 0; k < d.Lines.Count && k < 5; k++)
                {
                    Ui.Text(g, d.Lines[k].Key, Ui.F9, Ui.Dim, tx, c.Y + 63 + k * 21);
                    Ui.Text(g, d.Lines[k].Value, Ui.F9, Color.White, tx + 92, c.Y + 63 + k * 21);
                }
            }
        }
    }

    // The same reading as the tray icon: level in its colour, and a white cap past it that pulses while charging.
    void DrawRing(Graphics g, Rectangle r, DeviceInfo d)
    {
        const float Thick = 8f, Cap = 18f;
        var arc = new RectangleF(r.X + Thick / 2, r.Y + Thick / 2, r.Width - Thick, r.Height - Thick);
        using (var track = new Pen(Ui.Edge, Thick)) g.DrawEllipse(track, arc);
        bool known = d.Percent >= 0 && d.Percent <= 100;
        if (known)
        {
            float sweep = Math.Max(8f, 360f * d.Percent / 100f);
            using (var pen = new Pen(Hub.LevelColor(d.Percent, d.Grey), Thick)) g.DrawArc(pen, arc, -90f, sweep);
            // The cap starts a little inside the level (two arcs that only touch leave a dark hairline), and is drawn as one solid colour,
            // white faded towards what lies under it, so that the overlap does not show brighter as it pulses.
            if (d.Charging) using (var cap = new Pen(Hub.Fade(Color.White, sweep > 360f - Cap ? Hub.LevelColor(d.Percent, d.Grey) : Ui.Edge, capAlpha), Thick)) g.DrawArc(cap, arc, -90f + Math.Min(sweep, 360f - Cap) - 2f, Cap + 2f);
        }
        string text = known ? d.Percent + "%" : "–";
        Size sz = Ui.Measure(g, text, Ui.F14b);
        Ui.Text(g, text, Ui.F14b, known && !d.Grey ? Color.White : Ui.Dim, r.X + (r.Width - sz.Width) / 2 + 1, r.Y + (r.Height - sz.Height) / 2);
    }

    // AirPods: one ring in three segments. The left and right bud up each side, filling from the bottom as a level rises,
    // and the case along the bottom, filling left to right. Each level is written inside, next to its segment.
    static readonly Font RingFont = new Font("Segoe UI", 10.5f);   // the three levels inside the AirPods' ring
    void DrawRings(Graphics g, Rectangle r, DeviceInfo d)
    {
        const float Thick = 8f, Span = 104f, Cap = 18f;   // a third of the ring each, less a gap at both ends
        var arc = new RectangleF(r.X + Thick / 2, r.Y + Thick / 2, r.Width - Thick, r.Height - Thick);
        float[] start = { 158f, 22f, 142f }; int[] dir = { 1, -1, -1 };   // degrees clockwise from 3 o'clock; +1 fills clockwise
        int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        // Each number sits on the line from the centre to the middle of its segment, all three the same distance out.
        PointF[] at = { new PointF(cx - 15.6f, cy - 9f), new PointF(cx + 15.6f, cy - 9f), new PointF(cx, cy + 17f) };
        for (int k = 0; k < 3 && k < d.Multi.Length; k++)
        {
            using (var track = new Pen(Ui.Edge, Thick)) g.DrawArc(track, arc, start[k], dir[k] * Span);
            int pct = d.Multi[k]; bool known = pct >= 0 && pct <= 100, grey = d.Grey || (d.MultiGrey != null && d.MultiGrey[k]);
            if (known)
            {
                float sweep = Math.Max(8f, Span * pct / 100f);
                using (var pen = new Pen(Hub.LevelColor(pct, grey), Thick)) g.DrawArc(pen, arc, start[k], dir[k] * sweep);
                if (d.MultiCharging != null && d.MultiCharging[k])
                    using (var cap = new Pen(Hub.Fade(Color.White, sweep > Span - Cap ? Hub.LevelColor(pct, grey) : Ui.Edge, capAlpha), Thick)) g.DrawArc(cap, arc, start[k] + dir[k] * (Math.Min(sweep, Span - Cap) - 2f), dir[k] * (Cap + 2f));
            }
            string text = known ? pct.ToString() : "–";
            using (var sf = new StringFormat(StringFormat.GenericTypographic)) using (var br = new SolidBrush(known && !grey ? Color.White : Ui.Dim))
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                g.DrawString(text, RingFont, br, at[k], sf);
            }
        }
    }

    static void DrawPill(Graphics g, DeviceInfo d, int right, int top)
    {
        Color back = d.StateKind == 1 ? Color.FromArgb(31, 59, 39) : d.StateKind == 2 ? Color.FromArgb(61, 52, 32) : d.StateKind == 3 ? Color.FromArgb(72, 32, 30) : Ui.Hover;
        Color fore = d.StateKind == 1 ? Color.FromArgb(127, 220, 147) : d.StateKind == 2 ? Ui.Amber : d.StateKind == 3 ? Color.FromArgb(244, 130, 120) : Color.FromArgb(215, 215, 222);
        Size sz = Ui.Measure(g, d.State, Ui.F85);
        var r = new Rectangle(right - sz.Width - 20, top, sz.Width + 20, 22);
        using (GraphicsPath gp = Ui.RoundRect(r, 11)) using (var b = new SolidBrush(back)) g.FillPath(b, gp);
        Ui.Text(g, d.State, Ui.F85, fore, r.X + 10, r.Y + (r.Height - sz.Height) / 2);
    }
}

// One device's battery over the last 30 days, opened from its card on the Devices page: four figures, a chart of the level on battery
// with the charges shaded and each stretch's drain, and the charges listed.
class HistoryPage : Panel
{
    const int Pad = 16, TilesY = 48, TileH = 58, ChartY = 118, ChartH = 232, ListY = 366, RowH = 22, MaxRows = 8;
    static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
    HubActions a;
    int dev; string title = "";
    BatteryReport r = new BatteryReport();
    Rectangle backRect; bool backHover;
    public Action Back;
    // The range the chart and the charges list cover; the same for every device, and kept while the app runs.
    static readonly string[] RangeNames = { "7 days", "30 days", "90 days", "All" };
    static readonly int[] RangeDays = { 7, 30, 90, 0 };
    static int range = 1;
    Segmented pick = new Segmented();
    // The AirPods' page has two settings above its figures: switch the sound to them when they connect, and pause when a bud is taken out.
    const int OptRow = 36, OptGap = 6, OptH = 2 * OptRow + OptGap + 10, AirPods = 3;
    ToggleSwitch autoPause = new ToggleSwitch(), autoOutput = new ToggleSwitch();
    int Shift { get { return dev == AirPods ? OptH : 0; } }

    public HistoryPage(HubActions a)
    {
        autoPause.BackColor = Ui.Card; autoPause.Size = new Size(30, 16); autoPause.Visible = false;
        autoPause.Click += delegate { if (a.SetAirPodsPause != null) { a.SetAirPodsPause(!autoPause.Checked); autoPause.Checked = a.GetAirPodsPause(); } };
        Controls.Add(autoPause);
        autoOutput.BackColor = Ui.Card; autoOutput.Size = new Size(30, 16); autoOutput.Visible = false;
        autoOutput.Click += delegate { if (a.SetAirPodsOutput != null) { a.SetAirPodsOutput(!autoOutput.Checked); autoOutput.Checked = a.GetAirPodsOutput(); } };
        Controls.Add(autoOutput);
        this.a = a; BackColor = Ui.Bg; DoubleBuffered = true; AutoScroll = true; Ui.DarkScroll(this);
        pick.RowH = 28; pick.Track = Ui.Card; pick.BackColor = Ui.Bg; pick.SetItems(RangeNames, range);
        pick.Picked += delegate(int i) { range = i; pick.SetItems(RangeNames, range); Reload(); };
        Controls.Add(pick);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        pick.SetBounds(Pad + CardW - 252, 10 + AutoScrollPosition.Y, 252, pick.HeightFor());
        autoOutput.Location = new Point(Pad + CardW - 14 - autoOutput.Width, TilesY + (OptRow - autoOutput.Height) / 2 + AutoScrollPosition.Y);
        autoPause.Location = new Point(Pad + CardW - 14 - autoPause.Width, TilesY + OptRow + OptGap + (OptRow - autoPause.Height) / 2 + AutoScrollPosition.Y);
    }

    public void ShowDevice(int dev, string title)
    {
        this.dev = dev; this.title = title;
        autoPause.Visible = dev == AirPods && a.GetAirPodsPause != null; if (autoPause.Visible) autoPause.Checked = a.GetAirPodsPause();
        autoOutput.Visible = dev == AirPods && a.GetAirPodsOutput != null; if (autoOutput.Visible) autoOutput.Checked = a.GetAirPodsOutput();
        AutoScrollPosition = new Point(0, 0); pick.SetItems(RangeNames, range); PerformLayout(); Reload();
    }

    public void Reload()
    {
        if (a.History != null) r = a.History(dev, RangeDays[range]);
        int rows = Math.Min(MaxRows, r.Charges.Count) + (r.Charges.Count > MaxRows ? 1 : 0);
        AutoScrollMinSize = new Size(0, Shift + ListY + 34 + Math.Max(1, rows) * RowH + (r.Rough ? 44 : 26) + Pad);
        Invalidate();
    }

    int CardW { get { return ClientSize.Width - 2 * Pad; } }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool on = backRect.Contains(e.X, e.Y - AutoScrollPosition.Y);
        if (on != backHover) { backHover = on; Cursor = on ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (backHover) { backHover = false; Cursor = Cursors.Default; Invalidate(); } }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && backRect.Contains(e.X, e.Y - AutoScrollPosition.Y) && Back != null) { backHover = false; Cursor = Cursors.Default; Back(); }
    }

    static string Span(TimeSpan t)
    {
        if (t.TotalMinutes < 60) return Math.Max(1, (int)Math.Round(t.TotalMinutes)) + " min";
        if (t.TotalHours < 24) return (int)t.TotalHours + " h" + (t.Minutes > 0 ? " " + t.Minutes.ToString("00") : "");
        return (int)t.TotalDays + " d" + (t.Hours > 0 ? " " + t.Hours + " h" : "");
    }
    static string Day(DateTime t) { return t.ToString("MMM d", Inv); }
    static string PerDay(double d) { return d.ToString(d < 10 ? "0.#" : "0", Inv) + "%"; }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.TranslateTransform(0, AutoScrollPosition.Y);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int cw = CardW;

        // Back link and title
        string back = "‹  Back";
        Size bs = Ui.Measure(g, back, Ui.F9);
        backRect = new Rectangle(Pad - 4, 14, bs.Width + 8, 24);
        Ui.Text(g, back, Ui.F9, backHover ? Color.White : Ui.Dim, Pad, 18);
        Ui.Text(g, title + " battery", Ui.F11b, Color.White, backRect.Right + 14, 15);
        if (Shift > 0)
        {
            string[] labels = { "Switch the sound to the AirPods when they connect", "Pause when a bud is taken out, resume when it is put back" };
            for (int i = 0; i < labels.Length; i++)
            {
                var opt = new Rectangle(Pad, TilesY + i * (OptRow + OptGap), cw, OptRow);
                using (var card = new SolidBrush(Ui.Card)) using (GraphicsPath gp = Ui.RoundRect(opt, 8)) g.FillPath(card, gp);
                Ui.Text(g, labels[i], Ui.F9, Color.White, opt.X + 14, opt.Y + (opt.Height - Ui.Measure(g, labels[i], Ui.F9).Height) / 2);
            }
            g.TranslateTransform(0, Shift);   // everything below sits lower by the height of that row
        }

        // Figures
        BatteryReport.Charge last = r.Charges.Count > 0 ? r.Charges[r.Charges.Count - 1] : null;
        var tiles = new string[][]
        {
            r.PerHourOn > 0 ? new string[] { "Drain, last 2 weeks", PerDay(r.PerHourOn) + " an hour" } : new string[] { "Drain, last 2 weeks", r.PerDay > 0 && !r.Rough ? PerDay(r.PerDay) + " a day" : "Not enough yet" },
            r.PerHourOn > 0 ? new string[] { "A full charge lasts", "About " + Math.Round(100 / r.PerHourOn) + " h of use" } : new string[] { "A full charge lasts", r.PerDay > 0 && !r.Rough ? (100 / r.PerDay >= 2 ? "About " + Math.Round(100 / r.PerDay) + " days" : "About " + Math.Round(2400 / r.PerDay) + " h") : "–" },
            last == null ? new string[] { "Last charge", "–" }
                : last.Ongoing ? new string[] { "Charging since " + last.From.ToString("HH:mm", Inv), "From " + last.FromPct + "%" }
                : new string[] { "Last charge, " + Day(last.From), last.ToPct < 0 ? "From " + last.FromPct + "%" : last.FromPct + " → " + last.ToPct + "%" },
            // Over all the history, whatever the range: points charged / 100. Only since Switchboard started recording, not the battery's life.
            r.Cycles < 0 ? new string[] { "Charge cycles", "–" } : new string[] { "Cycles since " + Day(r.CyclesSince), "About " + r.Cycles.ToString(r.Cycles < 10 ? "0.0" : "0", Inv) },
        };
        int tw = (cw - 3 * 8) / 4;
        using (var card = new SolidBrush(Ui.Card))
            for (int i = 0; i < 4; i++)
            {
                var t = new Rectangle(Pad + i * (tw + 8), TilesY, tw, TileH);
                using (GraphicsPath gp = Ui.RoundRect(t, 8)) g.FillPath(card, gp);
                Ui.Text(g, tiles[i][0], Ui.F85, Ui.Dim, t.X + 10, t.Y + 9);
                Font vf = Ui.Measure(g, tiles[i][1], Ui.F11b).Width <= tw - 18 ? Ui.F11b : Ui.F9b;
                Ui.Text(g, tiles[i][1], vf, Color.White, t.X + 10, t.Y + 29);
            }

        PaintChart(g, new Rectangle(Pad, ChartY, cw, ChartH));
        PaintCharges(g, cw);
    }

    void PaintChart(Graphics g, Rectangle card)
    {
        using (var b = new SolidBrush(Ui.Card)) using (GraphicsPath gp = Ui.RoundRect(card, 10)) g.FillPath(b, gp);
        var plot = new Rectangle(card.X + 40, card.Y + 30, card.Width - 40 - 16, card.Height - 30 - 30);
        DateTime start = r.Start, end = r.End;
        if ((end - start).TotalDays < 1) start = end.AddDays(-1);
        double spanT = (end - start).Ticks;
        Func<DateTime, float> X = delegate(DateTime t) { return plot.X + (float)((t - start).Ticks / spanT * plot.Width); };
        Func<int, float> Y = delegate(int p) { return plot.Bottom - p / 100f * plot.Height; };

        // Legend, top right
        string lg = "Charging";
        Size ls = Ui.Measure(g, lg, Ui.F85);
        int lx = plot.Right - ls.Width;
        using (var band = new SolidBrush(Color.FromArgb(34, 255, 255, 255))) g.FillRectangle(band, lx - 18, card.Y + 11, 12, 10);
        Ui.Text(g, lg, Ui.F85, Ui.Dim, lx, card.Y + 8);
        int days = RangeDays[range];
        Ui.Text(g, days > 0 && r.Start <= r.End.AddDays(-days + 1) ? "Last " + days + " days" : "Since " + Day(r.Start), Ui.F85, Ui.Dim, plot.X, card.Y + 8);

        using (var grid = new Pen(Color.FromArgb(46, 47, 57))) using (var axis = new Pen(Ui.Edge))
            foreach (int p in new int[] { 100, 50, 0 })
            {
                g.DrawLine(p == 0 ? axis : grid, plot.X, Y(p), plot.Right, Y(p));
                string s = p.ToString(Inv); Size sz = Ui.Measure(g, s, Ui.F85);
                Ui.Text(g, s, Ui.F85, Ui.Dim, plot.X - 8 - sz.Width, (int)Y(p) - sz.Height / 2);
            }

        if (r.Lines.Count == 0 && r.Charges.Count == 0)
        {
            Ui.Text(g, "No battery readings recorded yet.", Ui.F9, Ui.Dim, plot.X + 12, plot.Y + plot.Height / 2 - 20);
            return;
        }

        // Day labels, at midnights, as many as fit
        int dayCount = Math.Max(1, (int)Math.Ceiling((end - start).TotalDays));
        int step = 1; while (plot.Width / (double)dayCount * step < 58) step++;
        for (DateTime d = start.Date.AddDays(1); d < end; d = d.AddDays(step))
        {
            string s = Day(d); Size sz = Ui.Measure(g, s, Ui.F85); float x = X(d);
            using (var tick = new Pen(Ui.Edge)) g.DrawLine(tick, x, plot.Bottom, x, plot.Bottom + 4);
            Ui.Text(g, s, Ui.F85, Ui.Dim, (int)Math.Max(plot.X, Math.Min(plot.Right - sz.Width, x - sz.Width / 2f)), plot.Bottom + 8);
        }

        // Charges: a band, and a dashed line from the level before to the level after
        using (var band = new SolidBrush(Color.FromArgb(22, 255, 255, 255))) using (var dash = new Pen(Color.FromArgb(120, 170, 170, 180), 1.5f))
        {
            dash.DashStyle = DashStyle.Dash;
            foreach (BatteryReport.Charge c in r.Charges)
            {
                float x0 = X(c.From), x1 = Math.Max(x0 + 3, X(c.To));
                g.FillRectangle(band, x0, plot.Y, x1 - x0, plot.Height);
                if (c.ToPct >= 0) g.DrawLine(dash, x0, Y(c.FromPct), x1, Y(c.ToPct));
            }
        }

        // The level on battery
        using (var pen = new Pen(Ui.Accent, 2f))
        {
            pen.LineJoin = LineJoin.Round; pen.StartCap = pen.EndCap = LineCap.Round;
            foreach (var seg in r.Lines)
            {
                if (seg.Count == 1) { g.FillEllipse(Brushes.White, X(seg[0].Key) - 2, Y(seg[0].Value) - 2, 4, 4); continue; }
                var pts = new PointF[seg.Count];
                for (int i = 0; i < seg.Count; i++) pts[i] = new PointF(X(seg[i].Key), Y(seg[i].Value));
                g.DrawLines(pen, pts);
            }
        }

        // Each stretch's drain, above its middle, where there is room
        foreach (BatteryReport.Stretch s in r.Stretches)
        {
            if (s.PerDay <= 0) continue;
            string t = PerDay(s.PerDay) + "/day"; Size sz = Ui.Measure(g, t, Ui.F85);
            float x0 = X(s.From), x1 = X(s.To);
            if (x1 - x0 < sz.Width + 8) continue;
            // Above the highest point of the line under the label, or, with no room there, under its lowest point.
            float lx0 = (x0 + x1 - sz.Width) / 2 - 12, lx1 = lx0 + sz.Width + 24; int hi = -1, lo = 101;
            foreach (var seg in r.Lines)
                for (int i = 0; i < seg.Count; i++)
                {
                    float x = X(seg[i].Key);
                    bool spans = i + 1 < seg.Count && x < lx0 && X(seg[i + 1].Key) > lx1;   // a long flat piece that runs right under it
                    if ((x >= lx0 && x <= lx1) || spans) { hi = Math.Max(hi, seg[i].Value); lo = Math.Min(lo, seg[i].Value); }
                }
            if (hi < 0) { hi = Math.Max(s.FromPct, s.ToPct); lo = Math.Min(s.FromPct, s.ToPct); }
            int y = (int)(Y(hi) - sz.Height - 6);
            if (y < plot.Y + 2) y = (int)Y(lo) + 8;
            Ui.Text(g, t, Ui.F85, Ui.Dim, (int)((x0 + x1 - sz.Width) / 2), y);
        }
    }

    void PaintCharges(Graphics g, int cw)
    {
        int y = ListY;
        Ui.Text(g, "Charges", Ui.F9b, Color.FromArgb(215, 215, 222), Pad, y);
        string count = r.Charges.Count + (r.Charges.Count == 1 ? " charge" : " charges") + " in this range" + (r.Rough && r.Unseen > 0 ?", and " + r.Unseen + " points gained while it was off" : "");
        Size cs = Ui.Measure(g, count, Ui.F85);
        Ui.Text(g, count, Ui.F85, Ui.Dim, Pad + cw - cs.Width, y + 1);
        using (var line = new Pen(Ui.Raised)) g.DrawLine(line, Pad, y + 21, Pad + cw, y + 21);
        int[] col = { Pad, Pad + 128, Pad + 238, Pad + 338 };
        string[] head = { "Started", "From → to", "Took", "Then lasted" };
        y += 30;
        for (int i = 0; i < 4; i++) Ui.Text(g, head[i], Ui.F85, Ui.Dim, col[i], y);
        y += RowH;
        if (r.Charges.Count == 0) { Ui.Text(g, "None in this range.", Ui.F9, Ui.Dim, Pad, y); y += RowH; }
        for (int k = r.Charges.Count - 1, n = 0; k >= 0 && n < MaxRows; k--, n++)
        {
            BatteryReport.Charge c = r.Charges[k];
            string lasted = c.Ongoing ? "Charging now" : k + 1 < r.Charges.Count ? Span(r.Charges[k + 1].From - c.To) : "On battery now, " + Span(r.End - c.To);
            string[] cells =
            {
                Day(c.From) + "  " + c.From.ToString("HH:mm", Inv),
                c.Ongoing ? c.FromPct + "% → now" : c.ToPct < 0 ? c.FromPct + " → ?" : c.FromPct + " → " + c.ToPct + "%",
                Span(c.To - c.From),
                lasted,
            };
            for (int i = 0; i < 4; i++) Ui.Text(g, cells[i], Ui.F9, c.Ongoing && i > 0 ? Ui.Amber : Color.White, col[i], y);
            y += RowH;
        }
        if (r.Charges.Count > MaxRows) { Ui.Text(g, "and " + (r.Charges.Count - MaxRows) + " earlier", Ui.F9, Ui.Dim, Pad, y); y += RowH; }
        y += 6;
        Ui.Text(g, "\"To\" is the level a quarter of an hour after unplugging, once the reading has settled.", Ui.F85, Ui.Dim, Pad, y);
        if (r.Rough) Ui.Text(g, dev == AirPods ? "AirPods report in steps of 10%, and only while near this PC, so these figures are rough." : "The headset reports only while it is on, so its figures are rough. \"?\": not switched on since.", Ui.F85, Ui.Dim, Pad, y + 18);
    }
}

// Games page. Changes are written to config.ini and take effect straight away, as they do from the tray menu.
class GamesPage : Panel
{
    HubActions a;

    public GamesPage(HubActions a) { this.a = a; BackColor = Ui.Bg; AutoScroll = true; Ui.DarkScroll(this); }

    public void Reload()
    {
        Config cfg = a.Cfg();
        HashSet<string> running = Native.RunningExeNames();
        SuspendLayout();
        AutoScrollPosition = new Point(0, 0);
        Ui.ClearAndDispose(this);
        var rows = new List<Control>();
        rows.Add(Ui.Section("Games"));
        rows.Add(Ui.MakeRow(24, Ui.MakeLabel("While a listed program runs, its mode is on. If several run, the first listed wins.", true, Ui.F85), 16));
        if (cfg.Games.Count + cfg.LostGames.Count == 0) rows.Add(Ui.MakeRow(34, Ui.MakeLabel("No games yet.", true, Ui.F9), 16));
        else rows.Add(Ui.MakeRow(22, Ui.MakeLabel("Program", true, Ui.F85), 16, Ui.MakeLabel("Mode", true, Ui.F85), 276));
        foreach (KeyValuePair<string, int> g in cfg.Games)
        {
            string exe = g.Key;
            var name = new Label(); name.AutoSize = false; name.AutoEllipsis = true; name.Size = new Size(250, 20); name.ForeColor = Color.White; name.Font = Ui.F9;
            name.Text = exe + (running.Contains(exe) ? "  (running now)" : "");
            ComboBox mode = Ui.MakeCombo(180);
            foreach (Mode m in cfg.Modes) mode.Items.Add(m.Name);
            mode.SelectedIndex = g.Value - 1;
            mode.SelectedIndexChanged += delegate { a.SetGame(exe, mode.SelectedIndex + 1); };
            Button remove = Ui.MakeButton("×", 28, false); remove.Font = new Font("Segoe UI", 11f);
            remove.Click += delegate { a.SetGame(exe, 0); };
            rows.Add(Ui.MakeRow(34, name, 18, mode, 276, remove, 466));
        }

        // A game whose mode name matches no mode (a typo, or a mode renamed by hand): shown so that it can be given a mode or removed.
        foreach (KeyValuePair<string, string> g in cfg.LostGames)
        {
            string exe = g.Key;
            var name = new Label(); name.AutoSize = false; name.AutoEllipsis = true; name.Size = new Size(250, 20); name.ForeColor = Ui.Amber; name.Font = Ui.F9;
            name.Text = exe + "  (no mode \"" + g.Value + "\")";
            ComboBox mode = Ui.MakeCombo(180);
            foreach (Mode m in cfg.Modes) mode.Items.Add(m.Name);
            mode.SelectedIndexChanged += delegate { a.SetGame(exe, mode.SelectedIndex + 1); };
            Button remove = Ui.MakeButton("×", 28, false); remove.Font = new Font("Segoe UI", 11f);
            remove.Click += delegate { a.SetGame(exe, 0); };
            rows.Add(Ui.MakeRow(34, name, 18, mode, 276, remove, 466));
        }

        // Both ways of adding ask for the mode first, so adding a program that is running does not switch modes by surprise.
        Button addFile = Ui.MakeButton("Add program...", 120, false);
        addFile.Click += delegate
        {
            var menu = new ContextMenuStrip();
            for (int i = 0; i < cfg.Modes.Count; i++)
            {
                int number = i + 1; string modeName = cfg.Modes[i].Name;
                menu.Items.Add("Use " + modeName + "...", null, delegate
                {
                    using (var dlg = new OpenFileDialog())
                    {
                        dlg.Title = "Choose the game's .exe (" + modeName + ")"; dlg.Filter = "Programs (*.exe)|*.exe";
                        if (dlg.ShowDialog(FindForm()) == DialogResult.OK) a.SetGame(Path.GetFileName(dlg.FileName), number);
                    }
                });
            }
            menu.Show(addFile, new Point(0, addFile.Height));
        };
        Button addRunning = Ui.MakeButton("Add running program", 160, false);
        addRunning.Click += delegate
        {
            var menu = new ContextMenuStrip();
            foreach (string exe in a.RunningPrograms())
            {
                string name = exe;
                if (cfg.Games.Exists(delegate(KeyValuePair<string, int> g) { return string.Equals(g.Key, name, StringComparison.OrdinalIgnoreCase); })) continue;
                var item = new ToolStripMenuItem(name);
                for (int i = 0; i < cfg.Modes.Count; i++)
                {
                    int number = i + 1;
                    item.DropDownItems.Add(cfg.Modes[i].Name, null, delegate { a.SetGame(name, number); });
                }
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0) { var none = new ToolStripMenuItem("(no other programs running)"); none.Enabled = false; menu.Items.Add(none); }
            menu.Show(addRunning, new Point(0, addRunning.Height));
        };
        rows.Add(Ui.MakeRow(52, addFile, 16, addRunning, 144));

        int y = 0;
        foreach (Control r in rows) { r.Location = new Point(0, y); y += r.Height; Controls.Add(r); }
        ResumeLayout();
    }
}

// The two pages that edit config.ini: Settings (general options) and Modes (keyboard profile names and the modes), split so that
// neither needs scrolling. Each has its own Save and writes only its own part. Nothing is written until Save.
class SettingsPage : Panel
{
    class ModeRow { public Panel Row; public TextBox Name; public ComboBox Kb, Mouse, Out; public Label KbInfo, MouseInfo; public int OrigIndex = -1;
        public List<string> Outs = new List<string>();   // the output device behind each choice in Out, by its name in Windows; "" = no change
        public string Output { get { return Out.SelectedIndex >= 0 ? Outs[Out.SelectedIndex] : ""; } }
        public ComboBox LightMode; public LightSlider Bright; public Label BrightText;
        public int Light { get { return LightMode.SelectedIndex <= 0 ? -1 : LightMode.SelectedIndex == 1 ? 0 : Bright.Value; } }
        public List<int> Slots = new List<int>();   // the mouse slot behind each choice in Mouse; 0 = don't change
        public int Slot { get { return Mouse.SelectedIndex >= 0 ? Slots[Mouse.SelectedIndex] : 0; } } }

    HubActions a;
    Action afterSave;
    int kind;   // which page this is: 0 the general settings, 1 the modes, 2 the widget
    Panel body = new Panel();
    Label status = new Label();
    List<Control> top = new List<Control>(), bottom = new List<Control>();   // the rows before the modes, and after them
    Panel addModeRow;
    List<string> presentOuts = new List<string>();   // every output device there is now, hidden ones too, by name in Windows
    List<KeyValuePair<string, string>> modeOuts = new List<KeyValuePair<string, string>>();   // the output devices a mode can set: name in Windows, what to call it
    List<ModeRow> modes = new List<ModeRow>();
    ComboBox defaultMode;
    TextBox lowBattery, overlaySec, keepAwake, pulseSec, chargedLevel, cableHours;
    ComboBox overlayPos;
    static readonly string[] Corners = { "bottom-right", "bottom-center", "bottom-left", "top-right", "top-center", "top-left" };
    CheckBox chargedNotice, autoStart, noteGg, noteGhub;
    ComboBox widgetLayout; TextBox widgetOpacity; Pill widgetHide, widgetLock, widgetSnap, widgetTop;
    // The audio side as the page has it, saved or not: the list for devices without one of their own, and each device's own list.
    ToggleSwitch widgetOn;
    ComboBox audFor; Pill audOwn; List<string> audForNames = new List<string>(); string audShown = ""; bool audLoading, audOutput, audPicked;   // audPicked: a device was chosen there by hand, so stay on it
    int audMask, audAbsent; List<int> audOrder = new List<int>();   // audAbsent: the bits of Sonar channels that GG does not have just now
    Dictionary<string, KeyValuePair<int, List<int>>> audBy = new Dictionary<string, KeyValuePair<int, List<int>>>(Config.DeviceNames);
    Pill[] widgetDet = new Pill[3];
    OrderList devList, audList;   // the widget's two sides, a line per row: the mode line (key -1) and the devices, the output device (7) and the audio
    Panel preview; Bitmap previewShot; StatusWidget previewWidget; HubStatus previewStatus = new HubStatus();
    List<KeyValuePair<string, TextBox>> outNames = new List<KeyValuePair<string, TextBox>>();   // an output device's name in Windows, and the box for what to call it
    Dictionary<string, Pill> outListed = new Dictionary<string, Pill>(Config.DeviceNames);   // by device: whether the widget's menu lists it
    List<Panel> outRows = new List<Panel>();   // the rows of those boxes, in the order shown, which is the order saved
    List<KeyValuePair<string, string>> otherOutNames = new List<KeyValuePair<string, string>>();   // names set for devices that are not there now: kept
    TextBox[] kbNames = new TextBox[3];
    CheckBox[] winLock = new CheckBox[3];
    bool autoStartWas;

    public SettingsPage(HubActions a, int kind, Action afterSave)
    {
        this.a = a; this.kind = kind; this.afterSave = afterSave; BackColor = Ui.Bg;
        var footer = new Panel(); footer.Dock = DockStyle.Bottom; footer.Height = 46; footer.BackColor = Ui.Bg;
        footer.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Ui.Hover)) e.Graphics.DrawLine(p, 0, 0, footer.Width, 0); };
        status.AutoSize = false; status.SetBounds(16, 12, 380, 22); status.TextAlign = ContentAlignment.MiddleLeft; status.ForeColor = Ui.Dim;
        status.Text = "Nothing changes until you save.";
        Button save = Ui.MakeButton("Save", 100, true); save.Location = new Point(408, 8); save.Click += delegate { SaveNow(false); };
        footer.Controls.AddRange(new Control[] { status, save });
        body.Dock = DockStyle.Fill; body.AutoScroll = true; body.BackColor = Ui.Bg; Ui.DarkScroll(body);
        Controls.Add(footer); Controls.Add(body); body.BringToFront();
        Rebuild();
    }

    // Reads config.ini again and shows what it holds, dropping unsaved edits.
    public void Rebuild()
    {
        body.SuspendLayout();
        body.AutoScrollPosition = new Point(0, 0);
        Ui.ClearAndDispose(body);
        top.Clear(); bottom.Clear(); modes.Clear(); addModeRow = null; preview = null;
        Config c = Config.Load(a.ConfigPath);
        if (kind == 1) BuildModes(c); else if (kind == 2) BuildWidget(c); else BuildGeneral(c);
        body.ResumeLayout();
        Restack();
        UpdatePreview();
        clean = Snapshot();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { if (previewWidget != null) previewWidget.Dispose(); if (previewShot != null) previewShot.Dispose(); }
        base.Dispose(disposing);
    }

    // A label with its field, and what the number in the field counts in after it.
    Panel SettingRow(string label, Control field) { return Ui.MakeRow(32, Ui.MakeLabel(label, false, Ui.F9), 16, field, 300); }
    Panel UnitRow(string label, Control field, string unit) { int after = 300 + field.Width + 8; return Ui.MakeRow(32, Ui.MakeLabel(label, false, Ui.F9), 16, field, 300, Ui.MakeLabel(unit, true, Ui.F85), after); }

    void BuildGeneral(Config c)
    {
        autoStartWas = a.GetAutoStart();
        top.Add(Ui.Section("Switching"));
        defaultMode = Ui.MakeCombo(180);
        defaultMode.Items.Add("Leave devices as they are");
        foreach (Mode m in c.Modes) defaultMode.Items.Add(m.Name);
        defaultMode.SelectedIndex = c.DefaultMode + 1;
        top.Add(SettingRow("Mode when no game is running", defaultMode));
        keepAwake = Ui.MakeText(Num(c.KeepAwakeMinutes), 60);
        top.Add(UnitRow("Keep keyboard awake in games", keepAwake, "minutes  (0 = off)"));

        top.Add(Ui.Section("On-screen notes"));
        overlaySec = Ui.MakeText(Num(c.OverlaySeconds), 60);
        top.Add(UnitRow("Show a mode switch for", overlaySec, "seconds  (0 = off)"));
        overlayPos = Ui.MakeCombo(180);
        foreach (string corner in Corners) overlayPos.Items.Add(char.ToUpper(corner[0]) + corner.Substring(1).Replace("-", " "));
        overlayPos.SelectedIndex = Math.Max(0, Array.IndexOf(Corners, c.OverlayPosition));
        top.Add(SettingRow("Position", overlayPos));

        top.Add(Ui.Section("Battery"));
        lowBattery = Ui.MakeText(string.Join(", ", c.LowBattery.ConvertAll(delegate(int n) { return n.ToString(); }).ToArray()), 60);
        top.Add(UnitRow("Warn when low at", lowBattery, "%  (several: 20, 10)"));
        chargedNotice = Ui.MakeCheck("Note when charged to", c.ChargedNotice);
        chargedLevel = Ui.MakeText(c.ChargedLevel.ToString(), 60);
        top.Add(Ui.MakeRow(32, chargedNotice, 18, chargedLevel, 300, Ui.MakeLabel("%  (100 = when full)", true, Ui.F85), 368));
        cableHours = Ui.MakeText(Num(c.CableReminderHours), 60);
        top.Add(UnitRow("Remind when left on the cable for", cableHours, "hours after charged  (0 = off)"));
        pulseSec = Ui.MakeText(Num(c.ChargePulseSeconds), 60);
        top.Add(UnitRow("Charging pulse on the tray icon", pulseSec, "seconds  (0 = steady)"));

        top.Add(Ui.Section("Reminders in the widget and the tray panel"));
        noteGg = Ui.MakeCheck("When SteelSeries GG is not running", c.NoteGg); noteGhub = Ui.MakeCheck("When Logitech G HUB is running", c.NoteGhub);
        top.Add(Ui.MakeRow(30, noteGg, 18, noteGhub, 262));

        top.Add(Ui.Section("Startup and file"));
        autoStart = Ui.MakeCheck("Start with Windows", autoStartWas);
        Button openIni = Ui.MakeButton("Open config.ini", 120, false);
        openIni.Click += delegate { System.Diagnostics.Process.Start("notepad.exe", "\"" + a.ConfigPath + "\""); };
        // For edits made in the file by hand: put them into effect and show them here. Deferred, as it rebuilds the page the button is on.
        Button reload = Ui.MakeButton("Reload from file", 130, false);
        reload.Click += delegate { BeginInvoke((MethodInvoker)delegate { a.SettingsSaved(); Rebuild(); afterSave(); ShowStatus("Reloaded from config.ini", false); }); };
        top.Add(Ui.MakeRow(44, autoStart, 18, openIni, 228, reload, 356));
    }

    // A card for one side of the widget: a title, the list of that side's rows and, beside the title, a hint or a control.
    Panel MakeCard(string title, OrderList list, int height, Control beside)
    {
        var p = new Panel(); p.Size = new Size(229, height); p.BackColor = Ui.Card;
        using (GraphicsPath gp = Ui.RoundRect(new Rectangle(0, 0, p.Width, p.Height), 6)) p.Region = new Region(gp);
        Label t = Ui.MakeLabel(title, false, Ui.F9b); t.Location = new Point(10, 8);
        if (beside == null) { Label hint = Ui.MakeLabel("drag to reorder", true, Ui.F85); hint.ForeColor = Color.FromArgb(120, 122, 134); beside = hint; hint.Location = new Point(p.Width - 10 - hint.PreferredWidth, 9); }
        else beside.Location = new Point(p.Width - 8 - beside.Width, 5);
        list.SetBounds(6, 32, p.Width - 12, list.Height);
        list.Changed += delegate { UpdatePreview(); };
        p.Controls.AddRange(new Control[] { t, beside, list });
        return p;
    }

    static string OutNameSaved(string device, Config c)
    {
        foreach (KeyValuePair<string, string> n in c.OutputNames) if (Config.SameOut(n.Key, device)) return n.Value;
        return Config.ShortOutput(device);
    }

    // What an output device is called: the name set for it (on this page if it is listed, else in the settings), or its short name.
    string OutName(string device, Config c)
    {
        foreach (KeyValuePair<string, TextBox> n in outNames) if (n.Key == device && n.Value.Text.Trim().Length > 0) return n.Value.Text.Trim();
        foreach (KeyValuePair<string, string> n in c.OutputNames) if (Config.SameOut(n.Key, device)) return n.Value;
        return Config.ShortOutput(device);
    }

    // Fills the audio list for the output device chosen above it: its own list if it has one, else the list of all the others, which
    // cannot be changed from there.
    void LoadAudio()
    {
        string dev = audForNames[Math.Max(0, audFor.SelectedIndex)]; audShown = dev;
        KeyValuePair<int, List<int>> own; bool has = audBy.TryGetValue(dev, out own);
        var set = new Config(); set.WidgetAudio = has ? own.Key : audMask; set.WidgetAudioOrder = has ? own.Value : audOrder;
        List<int> order = set.AudioOrder();
        foreach (int b in new int[] { 0, 8, 2, 3, 1, 4, 5, 6, 9 }) if (!order.Contains(b)) order.Add(b);   // what is off follows what is on
        string[] names = { "ChatMix dial", "Sonar: Master", "Sonar: Game", "Sonar: Chat", "Sonar: Mic", "Sonar: Media", "Sonar: Aux", "", "Windows volume", "AirPods: in ear" };
        audList.Items.Clear();
        audList.Add(7, "Output device's name", audOutput, true);
        foreach (int b in order) if ((audAbsent >> b & 1) == 0 || (set.WidgetAudio >> b & 1) != 0) audList.Add(b, names[b], (set.WidgetAudio >> b & 1) != 0, false);
        audList.Enabled = dev.Length == 0 || has; audList.Invalidate();
        bool was = audLoading; audLoading = true; audOwn.Visible = dev.Length > 0; audOwn.Checked = has; audLoading = was;
    }

    // Takes the audio list as it stands into what the page holds for the device it is showing.
    void StoreAudio()
    {
        if (!audList.Enabled) return;
        int mask = 0; var order = new List<int>();
        foreach (OrderList.Item it in audList.Items)
        {
            if (it.Key == 7) audOutput = it.On;
            else if (it.On) { mask |= 1 << it.Key; order.Add(it.Key); }
        }
        if (audShown.Length == 0) { audMask = mask; audOrder = order; }
        else audBy[audShown] = new KeyValuePair<int, List<int>>(mask, order);
    }

    void BuildWidget(Config c)
    {
        // On or off at once, as from the tray panel; the rest of the page waits for Save.
        widgetOn = new ToggleSwitch(); widgetOn.BackColor = Ui.Bg; widgetOn.Size = new Size(30, 16); widgetOn.Checked = c.Widget;
        widgetOn.Click += delegate { a.ToggleWidget(); };
        Label onLabel = Ui.MakeLabel("Show the widget", false, Ui.F9), previewLabel = Ui.MakeLabel("Preview, with the settings below as they are now", true, Ui.F85);
        previewLabel.ForeColor = Color.FromArgb(130, 132, 144);
        top.Add(Ui.MakeRow(28, onLabel, 16, widgetOn, 16 + onLabel.PreferredWidth + 10, previewLabel, 484 - previewLabel.PreferredWidth));
        // What the widget would look like with what is set below, before it is saved.
        preview = new Panel(); preview.Size = new Size(Ui.RowW, 102); preview.BackColor = Ui.Bg;
        preview.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var area = new Rectangle(16, 2, Ui.RowW - 32, 98);
            using (GraphicsPath gp = Ui.RoundRect(area, 6)) using (var b = new SolidBrush(Color.FromArgb(14, 14, 17))) g.FillPath(b, gp);
            if (previewShot == null) return;
            double k = Math.Min(1.0, Math.Min((area.Width - 16) / (double)previewShot.Width, area.Height / (double)previewShot.Height));
            int w = (int)(previewShot.Width * k), h = (int)(previewShot.Height * k);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(previewShot, area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        };
        top.Add(preview);

        devList = new OrderList(); devList.Add(-1, "Mode line", c.WidgetMode, true);
        string[] devNames = { "Keyboard", "Mouse", "Headset" };
        List<int> devOrder = c.DeviceOrder();
        for (int i = 0; i < devNames.Length; i++) if (!devOrder.Contains(i)) devOrder.Add(i);   // what is off follows what is on
        foreach (int i in devOrder) devList.Add(i, devNames[i], (c.WidgetDevices >> i & 1) != 0, false);
        // The audio side: one list for output devices in general, and a list of its own for any device that should differ.
        audMask = c.WidgetAudio & ~128; audOutput = (c.WidgetAudio & 128) != 0; audOrder = new List<int>(c.WidgetAudioOrder);
        audBy.Clear();
        foreach (KeyValuePair<string, KeyValuePair<int, List<int>>> own in c.AudioBy) audBy[own.Key] = new KeyValuePair<int, List<int>>(own.Value.Key, new List<int>(own.Value.Value));
        var there = AudioOut.Devices(); c.SortOutputs(there);
        // Sonar's Media and Aux channels exist only once they are added in GG, and each then has an output device of its own in Windows.
        // Without that device the channel is left off the list, unless it is switched on here (so that it can be switched off).
        audAbsent = 0;
        if (!there.Exists(delegate(KeyValuePair<string, string> d) { return d.Value.StartsWith("SteelSeries Sonar - Media"); })) audAbsent |= 1 << 5;
        if (!there.Exists(delegate(KeyValuePair<string, string> d) { return d.Value.StartsWith("SteelSeries Sonar - Aux"); })) audAbsent |= 1 << 6;
        // And the AirPods' in-ear row is only offered on a PC that has a pair among its Bluetooth devices.
        if (!BtPaired.AirPodsPaired()) audAbsent |= 1 << 9;
        audForNames.Clear(); audForNames.Add("");
        foreach (KeyValuePair<string, string> d in there) if (!audForNames.Contains(d.Value) && (!c.IsHidden(d.Value) || audBy.ContainsKey(d.Value))) audForNames.Add(d.Value);
        foreach (string known in audBy.Keys) if (!audForNames.Exists(delegate(string n) { return Config.SameOut(n, known); })) audForNames.Add(known);
        audFor = Ui.MakeCombo(146);
        foreach (string n in audForNames) audFor.Items.Add(n.Length == 0 ? "All other devices" : OutNameSaved(n, c));
        audList = new OrderList(); audList.Tag = audFor.Tag = "nosnap";
        int inUseBits = audMask; foreach (KeyValuePair<int, List<int>> own in audBy.Values) inUseBits |= own.Key;
        int lines = 10; foreach (int b in new int[] { 5, 6, 9 }) if ((audAbsent >> b & 1) != 0 && (inUseBits >> b & 1) == 0) lines--;
        for (int i = 0; i < lines; i++) audList.Add(i, "", false, false);   // as many lines as it can come to; LoadAudio fills them
        audList.Changed += delegate { StoreAudio(); };

        int cardH = Math.Max(32 + audList.Height + 31, 32 + devList.Height + 12 + 22 + 56);   // room for the audio lines, and for the devices with the pills under them
        Panel left = MakeCard("Left side: devices", devList, cardH, null), right = MakeCard("Audio for", audList, cardH, audFor);
        audOwn = new Pill("Own list for this device", false, Ui.Card); audOwn.Tag = "nosnap";
        audOwn.Location = new Point(8, 32 + audList.Height + 2);
        audOwn.CheckedChanged += delegate
        {
            if (audLoading) return;
            if (audOwn.Checked) audBy[audShown] = new KeyValuePair<int, List<int>>(audMask, new List<int>(audOrder)); else audBy.Remove(audShown);
            LoadAudio(); UpdatePreview();
        };
        right.Controls.Add(audOwn);
        // Start on the device that was being looked at or, until one is chosen, the one in use: its list is on the widget now.
        string keep = audPicked ? audShown : previewStatus.OutputFull;
        int start = audForNames.FindIndex(delegate(string n) { return n.Length > 0 && string.Equals(n, keep, StringComparison.OrdinalIgnoreCase); });
        audFor.SelectedIndex = Math.Max(0, start);
        LoadAudio();
        audFor.SelectedIndexChanged += delegate { if (!audLoading) audPicked = true; LoadAudio(); UpdatePreview(); };
        Label after = Ui.MakeLabel("Grey text after each device's name", true, Ui.F85); after.Location = new Point(10, 32 + devList.Height + 12);
        left.Controls.Add(after);
        string[] detNames = { "Profile or slot", "State", "Time left" };
        int px = 8, py = after.Top + 22;
        for (int i = 0; i < 3; i++)
        {
            widgetDet[i] = new Pill(detNames[i], (c.WidgetDetails >> i & 1) != 0, Ui.Card);
            if (px + widgetDet[i].Width > left.Width - 8) { px = 8; py += 28; }
            widgetDet[i].Location = new Point(px, py); px += widgetDet[i].Width + 6;
            widgetDet[i].CheckedChanged += delegate { UpdatePreview(); };
            left.Controls.Add(widgetDet[i]);
        }
        var cards = new Panel(); cards.Size = new Size(Ui.RowW, cardH + 2); cards.BackColor = Ui.Bg;
        left.Location = new Point(16, 0); right.Location = new Point(16 + left.Width + 10, 0);
        cards.Controls.Add(left); cards.Controls.Add(right);
        top.Add(cards);

        top.Add(Ui.Section("Look and position"));
        widgetLayout = Ui.MakeCombo(110); widgetLayout.Items.AddRange(new object[] { "Card", "Ring tiles" });
        widgetLayout.SelectedIndex = c.WidgetLayout == "rings" ? 1 : 0;
        widgetLayout.SelectedIndexChanged += delegate { UpdatePreview(); };
        widgetOpacity = Ui.MakeText(c.WidgetOpacity.ToString(), 46);
        top.Add(Ui.MakeRow(30, Ui.MakeLabel("Layout", true, Ui.F9), 16, widgetLayout, 84, Ui.MakeLabel("Opacity", true, Ui.F9), 222, widgetOpacity, 276, Ui.MakeLabel("%  (30 to 100)", true, Ui.F85), 330));
        widgetTop = new Pill("Always on top", c.WidgetOnTop, Ui.Bg); widgetLock = new Pill("Lock", c.WidgetLock, Ui.Bg); widgetSnap = new Pill("Snap to edges", c.WidgetSnap, Ui.Bg); widgetHide = new Pill("Hide in games", c.WidgetHideInGames, Ui.Bg);
        int px2 = 84; var posRow = new List<object> { Ui.MakeLabel("Position", true, Ui.F9), 16 };
        foreach (Pill pill in new Pill[] { widgetTop, widgetLock, widgetSnap, widgetHide }) { posRow.Add(pill); posRow.Add(px2); px2 += pill.Width + 6; }
        top.Add(Ui.MakeRow(30, posRow.ToArray()));

        // What to call each output device: the box holds the name in use, the automatic one until another is typed.
        top.Add(Ui.Section("Output devices: their order, whether the widget's menu lists them, and their names"));
        outNames.Clear(); otherOutNames.Clear(); outRows.Clear(); outListed.Clear();
        foreach (KeyValuePair<string, string> n in c.OutputNames)
            if (!there.Exists(delegate(KeyValuePair<string, string> d) { return Config.SameOut(d.Value, n.Key); })) otherOutNames.Add(n);
        foreach (KeyValuePair<string, string> d in there)
        {
            if (outNames.Exists(delegate(KeyValuePair<string, TextBox> o) { return o.Key == d.Value; })) continue;
            KeyValuePair<string, string> set = c.OutputNames.Find(delegate(KeyValuePair<string, string> n) { return Config.SameOut(n.Key, d.Value); });
            TextBox box = Ui.MakeText(set.Value ?? Config.ShortOutput(d.Value), 160);
            int paren = d.Value.IndexOf(" (SteelSeries Sonar Virtual");   // Sonar's devices all end the same way: leave that off
            string full = paren > 0 ? d.Value.Substring(0, paren) : d.Value;
            if (full.Length > 34) full = full.Substring(0, 33) + "…";
            var grip = new Grip();
            Label title = Ui.MakeLabel(full, c.IsHidden(d.Value), Ui.F9);
            var listed = new Pill("In menu", !c.IsHidden(d.Value), Ui.Bg); listed.Height = 22;
            listed.CheckedChanged += delegate { title.ForeColor = listed.Checked ? Color.White : Ui.Dim; };
            outListed[d.Value] = listed;
            Panel row = Ui.MakeRow(26, grip, 14, title, 34, listed, 258, box, 332);
            // The row is lit while its grip is held, so that it is plain which one is moving.
            grip.MouseDown += delegate { row.BackColor = grip.BackColor = listed.BackColor = Ui.Hover; listed.Invalidate(); };
            grip.MouseUp += delegate { row.BackColor = grip.BackColor = listed.BackColor = Ui.Bg; listed.Invalidate(); };
            // Dragging the grip moves the row among the others, as far as the mouse has gone.
            grip.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                int from = outRows.IndexOf(row), firstTop = outRows[0].Top;
                int to = Math.Max(0, Math.Min(outRows.Count - 1, (int)Math.Floor((body.PointToClient(Cursor.Position).Y - firstTop) / 26.0)));
                if (to == from) return;
                KeyValuePair<string, TextBox> name = outNames[from];
                outRows.RemoveAt(from); outRows.Insert(to, row); outNames.RemoveAt(from); outNames.Insert(to, name);
                for (int i = 0; i < outRows.Count; i++) { outRows[i].Top = firstTop + i * 26; top.Remove(outRows[i]); }
                top.AddRange(outRows);
            };
            top.Add(row); outRows.Add(row);
            outNames.Add(new KeyValuePair<string, TextBox>(d.Value, box));
        }
    }

    // Puts what the Widget page's controls say into c.
    void ReadWidget(Config c)
    {
        c.WidgetDevices = 0; c.WidgetAudio = 0; c.WidgetDetails = 0;
        c.WidgetDeviceOrder = new List<int>(); c.WidgetAudioOrder = new List<int>();
        foreach (OrderList.Item it in devList.Items)
        {
            if (it.Key < 0) c.WidgetMode = it.On;
            else if (it.On) { c.WidgetDevices |= 1 << it.Key; c.WidgetDeviceOrder.Add(it.Key); }
        }
        c.WidgetAudio = audMask | (audOutput ? 128 : 0); c.WidgetAudioOrder = new List<int>(audOrder);
        c.AudioBy = new Dictionary<string, KeyValuePair<int, List<int>>>(Config.DeviceNames);
        foreach (KeyValuePair<string, KeyValuePair<int, List<int>>> own in audBy) c.AudioBy[own.Key] = new KeyValuePair<int, List<int>>(own.Value.Key, new List<int>(own.Value.Value));
        for (int i = 0; i < 3; i++) if (widgetDet[i].Checked) c.WidgetDetails |= 1 << i;
        c.WidgetLayout = widgetLayout.SelectedIndex == 1 ? "rings" : "card";
    }

    // Draws the preview again: a widget of its own, never shown, set as the page says and with the readings of the moment.
    void UpdatePreview()
    {
        if (kind != 2 || preview == null || devList == null || widgetLayout == null || audFor == null || audFor.SelectedIndex < 0) return;
        try
        {
            Config c = a.Cfg().Copy(); ReadWidget(c); c.WidgetOpacity = 100;
            if (previewWidget == null || previewWidget.IsDisposed) previewWidget = new StatusWidget(a);
            // As it would be with the output device chosen on the audio card in use.
            HubStatus s = previewStatus.Copy(); string dev = audForNames[audFor.SelectedIndex];
            if (dev.Length > 0) { s.OutputFull = dev; s.Output = OutName(dev, c); }
            else if (audBy.ContainsKey(s.OutputFull)) s.OutputFull = "";
            previewWidget.Apply(c, s);
            var shot = new Bitmap(previewWidget.Width, previewWidget.Height);
            previewWidget.DrawToBitmap(shot, new Rectangle(0, 0, shot.Width, shot.Height));
            if (previewShot != null) previewShot.Dispose();
            previewShot = shot; preview.Invalidate();
        }
        catch { }
    }
    // A widget option was switched from the widget's menu while this page has unsaved changes: show that one option as it now is.
    public void SyncToggles()
    {
        if (kind != 2 || widgetLock == null || widgetLock.IsDisposed) return;
        Config c = a.Cfg(); widgetLock.Checked = c.WidgetLock; widgetSnap.Checked = c.WidgetSnap; widgetTop.Checked = c.WidgetOnTop;
    }
    public void SetStatus(HubStatus s) { previewStatus = s; if (kind == 2 && widgetOn != null && !widgetOn.IsDisposed) widgetOn.Checked = s.WidgetOn; if (kind == 2 && Visible) { ShowInUse(); UpdatePreview(); } }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) { ShowInUse(); UpdatePreview(); } }
    // Until a device is chosen by hand, the audio card shows the list of the output device in use.
    void ShowInUse()
    {
        if (kind != 2 || audFor == null || audPicked) return;
        int at = audForNames.FindIndex(delegate(string n) { return n.Length > 0 && string.Equals(n, previewStatus.OutputFull, StringComparison.OrdinalIgnoreCase); });
        if (at < 0 || at == audFor.SelectedIndex) return;
        audLoading = true; audFor.SelectedIndex = at; audLoading = false;
    }

    void BuildModes(Config c)
    {
        bool canLock = a.CanLock(), fromKb = a.NameFromKeyboard(0) || a.NameFromKeyboard(1) || a.NameFromKeyboard(2);
        top.Add(Ui.Section("Modes"));
        bottom.Add(Ui.Section("Keyboard profiles"));
        for (int i = 0; i < 3; i++)
        {
            kbNames[i] = Ui.MakeText(c.KbNames[i], 180);
            kbNames[i].TextChanged += delegate { RefreshChoices(); }; kbNames[i].ReadOnly = a.NameFromKeyboard(i);
            if (kbNames[i].ReadOnly) { kbNames[i].ForeColor = Ui.Dim; kbNames[i].TabStop = false; }   // read from the keyboard: shown, not edited here
            winLock[i] = Ui.MakeCheck("Lock Windows key", (c.WinLockMask & (1 << i)) != 0); winLock[i].Enabled = canLock;
            bottom.Add(Ui.MakeRow(32, Ui.MakeLabel("Profile " + (i + 1), true, Ui.F9), 16, kbNames[i], 84, winLock[i], 290));
        }
        string note = fromKb ? "Names set in Keychron Launcher are read from the keyboard." : !canLock ? "The Windows key lock needs custom firmware v5." : null;
        if (note != null) bottom.Add(Ui.MakeRow(24, Ui.MakeLabel(note, true, Ui.F85), 16));
        modeOuts.Clear();
        var outs = AudioOut.Devices(); c.SortOutputs(outs);
        presentOuts = outs.ConvertAll(delegate(KeyValuePair<string, string> d) { return d.Value; });
        foreach (KeyValuePair<string, string> d in outs) if (!c.IsHidden(d.Value)) modeOuts.Add(new KeyValuePair<string, string>(d.Value, OutNameSaved(d.Value, c)));
        for (int i = 0; i < c.Modes.Count; i++) AddModeRow(c.Modes[i].Name, c.Modes[i].Kb, c.Modes[i].Mouse, c.Modes[i].Light, c.Modes[i].Output).OrigIndex = i;
        Button addMode = Ui.MakeButton("Add mode", 100, false);
        addMode.Click += delegate
        {
            if (modes.Count >= 9) { ShowStatus("Nine modes at most (the tray icon shows one digit).", true); return; }
            AddModeRow("", 0, 0, -1, ""); RefreshChoices(); Restack(); body.ScrollControlIntoView(addModeRow); modes[modes.Count - 1].Name.Focus();
        };
        // Where the keyboard's profiles and the mouse's slots are set up.
        Button launcher = Ui.MakeButton("Open Keychron Launcher", 166, false);
        launcher.Click += delegate { try { System.Diagnostics.Process.Start("https://launcher.keychron.com/"); } catch (Exception ex) { ShowStatus("Couldn't open the browser: " + ex.Message, true); } };
        Button ghub = Ui.MakeButton("Open G HUB", 100, false);
        ghub.Click += delegate
        {
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"LGHUB\lghub.exe");
            if (!File.Exists(exe)) { ShowStatus("G HUB was not found in " + Path.GetDirectoryName(exe) + ".", true); return; }
            try { System.Diagnostics.Process.Start(exe); ShowStatus("G HUB opened. Close it again when done, or the mouse will not switch slots.", false); }
            catch (Exception ex) { ShowStatus("Couldn't open G HUB: " + ex.Message, true); }
        };
        addModeRow = Ui.MakeRow(42, addMode, 16, launcher, 484 - 100 - 8 - 166, ghub, 484 - 100);
        RefreshChoices();
    }

    static string Num(double d) { return d.ToString(System.Globalization.CultureInfo.InvariantCulture); }

    // A text box in a frame the height of a drop-down, as Ui.MakeRow gives the ones it is handed.
    static Control Framed(TextBox tb)
    {
        var frame = new Panel(); frame.BackColor = tb.BackColor; frame.BorderStyle = BorderStyle.FixedSingle; frame.Size = new Size(tb.Width, 24); frame.Cursor = Cursors.IBeam;
        tb.BorderStyle = BorderStyle.None; tb.Width = frame.Width - 12; tb.Location = new Point(5, Math.Max(0, (frame.ClientSize.Height - tb.Height) / 2));
        frame.Controls.Add(tb); frame.Click += delegate { tb.Focus(); };
        return frame;
    }

    // A mode is a card: its name, then a line for each device it sets - keyboard (profile and backlight), mouse, audio - with what the
    // chosen profile or slot is set to beside it.
    ModeRow AddModeRow(string name, int kb, int mouse, int light, string output)
    {
        var r = new ModeRow();
        var card = new Panel(); card.SetBounds(16, 0, 468, 162); card.BackColor = Ui.Card;
        using (GraphicsPath gp = Ui.RoundRect(new Rectangle(0, 0, card.Width, card.Height), 6)) card.Region = new Region(gp);
        r.Row = new Panel(); r.Row.Size = new Size(Ui.RowW, 170); r.Row.BackColor = Ui.Bg; r.Row.Controls.Add(card);
        const int X = 76, Y1 = 38, YL = 68, Y2 = 98, Y3 = 128;   // where the fields start, and the four lines: keyboard, its backlight, mouse, audio

        r.Name = Ui.MakeText(name, 170); r.Name.Font = Ui.F9b;
        Control nameBox = Framed(r.Name); nameBox.Location = new Point(10, 8);
        Button remove = Ui.MakeButton("×", 24, false); remove.Font = new Font("Segoe UI", 11f); remove.Size = new Size(24, 24); remove.Location = new Point(card.Width - 34, 8);
        remove.Click += delegate
        {
            if (modes.Count == 1) { ShowStatus("Keep at least one mode.", true); return; }
            modes.Remove(r); Restack();
        };

        // Keyboard: the profile, with what it is set to beside it.
        r.Kb = Ui.MakeCombo(96, delegate(int i) { return i >= 1 ? a.KbDetail(i) : ""; }); r.Kb.Location = new Point(X, Y1);
        r.Kb.Tag = kb;   // filled by RefreshChoices, which knows the profile names
        r.KbInfo = new Label(); r.MouseInfo = new Label();
        foreach (Label info in new Label[] { r.KbInfo, r.MouseInfo }) { info.AutoSize = false; info.AutoEllipsis = true; info.Font = Ui.F85; info.ForeColor = Color.FromArgb(140, 142, 154); info.BackColor = Color.Transparent; info.TextAlign = ContentAlignment.MiddleLeft; }
        r.KbInfo.SetBounds(X + 96 + 8, Y1 - 3, card.Width - (X + 96 + 8) - 8, 30);
        // Its backlight: left alone, off, or on at a brightness. The slider shows only with "On", and letting go of it shows that brightness on the keyboard.
        r.LightMode = Ui.MakeCombo(96); r.LightMode.Location = new Point(X, YL); r.LightMode.Enabled = a.CanLight();
        r.LightMode.Items.AddRange(new object[] { "No change", "Off", "On" });
        r.Bright = new LightSlider(); r.Bright.BackColor = Ui.Card; r.Bright.Width = 180; r.Bright.Location = new Point(X + 96 + 2, YL + 2); r.Bright.Value = light > 0 ? light : 60;
        r.BrightText = Ui.MakeLabel("", true, Ui.F9); r.BrightText.Location = new Point(X + 96 + 2 + 184, YL + 4);
        EventHandler showLight = delegate { bool on = r.LightMode.SelectedIndex == 2; r.Bright.Visible = r.BrightText.Visible = on; r.BrightText.Text = r.Bright.Value + "%"; };
        r.LightMode.SelectedIndexChanged += showLight; r.Bright.ValueChanged += showLight;
        r.Bright.Released += delegate { a.PreviewLight(r.Bright.Value); };
        r.LightMode.SelectedIndex = light < 0 ? 0 : light == 0 ? 1 : 2;

        // Mouse: the onboard slot. Slots the mouse has switched off are left out, except the one this mode already uses.
        r.Mouse = Ui.MakeCombo(96, delegate(int i) { return i >= 1 && i < r.Slots.Count ? a.MouseDetail(r.Slots[i]) : ""; }); r.Mouse.Location = new Point(X, Y2);
        r.Mouse.Items.Add("Don't change"); r.Slots.Add(0);
        for (int i = 1; i <= 5; i++) if (i == mouse || a.SlotInUse(i)) { r.Mouse.Items.Add(a.MouseName(i)); r.Slots.Add(i); }
        r.Mouse.SelectedIndex = Math.Max(0, r.Slots.IndexOf(mouse));
        r.MouseInfo.SetBounds(X + 96 + 8, Y2 - 3, card.Width - (X + 96 + 8) - 8, 30);

        // Audio: the output device to switch to.
        r.Out = Ui.MakeCombo(170); r.Out.Location = new Point(X, Y3); r.Out.Items.Add("No change"); r.Outs.Add("");
        foreach (KeyValuePair<string, string> d in modeOuts) { r.Out.Items.Add(d.Value); r.Outs.Add(d.Key); }
        int at = r.Outs.FindIndex(delegate(string n) { return n.Length > 0 && Config.SameDevice(n, output); });
        if (at < 0 && output.Length > 0) { r.Out.Items.Add(Config.ShortOutput(output) + (presentOuts.Exists(delegate(string n) { return Config.SameDevice(n, output); }) ? "  (hidden)" : "  (not there now)")); r.Outs.Add(output); at = r.Outs.Count - 1; }   // unplugged or hidden: kept
        r.Out.SelectedIndex = Math.Max(0, at);

        Label kbTag = Ui.MakeLabel("Keyboard", true, Ui.F9), lightTag = Ui.MakeLabel("Backlight", true, Ui.F9), mouseTag = Ui.MakeLabel("Mouse", true, Ui.F9), outTag = Ui.MakeLabel("Audio", true, Ui.F9);
        kbTag.Location = new Point(10, Y1 + 4); lightTag.Location = new Point(10, YL + 4); mouseTag.Location = new Point(10, Y2 + 4); outTag.Location = new Point(10, Y3 + 4);
        card.Controls.AddRange(new Control[] { nameBox, remove, kbTag, r.Kb, r.KbInfo, lightTag, r.LightMode, r.Bright, r.BrightText, mouseTag, r.Mouse, r.MouseInfo, outTag, r.Out });
        r.Kb.SelectedIndexChanged += delegate { ShowInfo(r); }; r.Mouse.SelectedIndexChanged += delegate { ShowInfo(r); };
        ShowInfo(r);
        modes.Add(r);
        return r;
    }

    static string LightName(int light) { return light < 0 ? "unchanged" : light == 0 ? "off" : light + "%"; }

    // Beside a mode's keyboard profile and mouse slot: what each is set to, as far as the devices have said.
    void ShowInfo(ModeRow m)
    {
        int kb = m.Kb.SelectedIndex, mouse = m.Slot;
        string k = kb >= 1 ? a.KbDetail(kb) : "", s = mouse >= 1 ? a.MouseDetail(mouse) : "";
        m.KbInfo.Text = kb < 1 ? "" : k.Length > 0 ? k : "not read yet: shown once this profile has been active";
        m.MouseInfo.Text = mouse < 1 ? "" : s.Length > 0 ? s : "not read from the mouse yet";
    }

    // Fills each mode's keyboard-profile drop-down from the current profile names, keeping its selection.
    void RefreshChoices()
    {
        foreach (ModeRow m in modes)
        {
            int kb = m.Kb.Items.Count > 0 ? m.Kb.SelectedIndex : (int)m.Kb.Tag;
            m.Kb.Items.Clear(); m.Kb.Items.Add("Don't change");
            for (int i = 0; i < 3; i++) m.Kb.Items.Add(kbNames[i].Text.Trim().Length > 0 ? kbNames[i].Text.Trim() : "Profile " + (i + 1));
            m.Kb.SelectedIndex = Math.Max(0, kb);
        }
    }

    // Stacks the rows top to bottom, keeping the scroll position.
    void Restack()
    {
        body.SuspendLayout();
        var rows = new List<Control>(top);
        foreach (ModeRow m in modes) rows.Add(m.Row);
        if (addModeRow != null) rows.Add(addModeRow);
        rows.AddRange(bottom);
        int scroll = -body.AutoScrollPosition.Y;
        body.AutoScrollPosition = new Point(0, 0);
        body.Controls.Clear();
        int y = 0;
        foreach (Control r in rows) { r.Location = new Point(0, y); y += r.Height; body.Controls.Add(r); }
        body.ResumeLayout();
        body.AutoScrollPosition = new Point(0, scroll);
    }

    void ShowStatus(string text, bool error) { status.Text = text; status.ForeColor = error ? Ui.Danger : Ui.Accent; }

    bool ReadNumber(TextBox box, string what, out double value)
    {
        if (double.TryParse(box.Text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 0) return true;
        ShowStatus(what + ": enter a number, 0 or more.", true); box.Focus(); return false;
    }

    // Saves the page. False if an entry needs fixing first (the status line says what) or it could not be written. With the window
    // closing, the pages are not built again afterwards: they are going, and another of them may still have changes of its own to save.
    public bool SaveNow(bool closing)
    {
        string done;
        try { done = kind == 1 ? SaveModes() : kind == 2 ? SaveWidget() : SaveGeneral(); }
        catch (Exception ex) { ShowStatus("Couldn't save: " + ex.Message, true); return false; }
        if (done == null) return false;
        a.SettingsSaved();
        if (closing) { clean = Snapshot(); return true; }
        Rebuild();
        afterSave();
        ShowStatus(done, false);
        return true;
    }

    // Everything on the page that Save would write, as one string: compared with how it was when the page was built, it tells whether
    // anything was changed. Left out: what shows a choice without being one (the device whose audio list is on view, and that list).
    string clean = "";
    public bool Dirty { get { return Snapshot() != clean; } }
    string Snapshot()
    {
        var sb = new System.Text.StringBuilder();
        Action<Control> walk = null;
        walk = delegate(Control c)
        {
            if ("nosnap".Equals(c.Tag)) return;
            if (c is TextBox) sb.Append(c.Text);
            else if (c is ComboBox) sb.Append(((ComboBox)c).SelectedIndex);
            else if (c is CheckBox) sb.Append(((CheckBox)c).Checked);
            else if (c is Pill) sb.Append(((Pill)c).Checked);
            else if (c is LightSlider) sb.Append(((LightSlider)c).Value);
            else if (c is OrderList) foreach (OrderList.Item it in ((OrderList)c).Items) sb.Append(it.Key).Append(it.On ? '+' : '-');
            sb.Append('|');
            foreach (Control child in c.Controls) walk(child);
        };
        foreach (Control row in body.Controls) walk(row);
        if (kind == 2)
        {
            foreach (KeyValuePair<string, TextBox> n in outNames) sb.Append(n.Key).Append('|');
            Func<int, List<int>, string> shown = delegate(int mask, List<int> order)
            {
                var set = new Config(); set.WidgetAudio = mask; set.WidgetAudioOrder = order;
                return string.Join(",", set.AudioOrder().ConvertAll(delegate(int i) { return i.ToString(); }).ToArray());
            };
            sb.Append(audOutput).Append(shown(audMask, audOrder));
            var keys = new List<string>(audBy.Keys); keys.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string k in keys) sb.Append('|').Append(Config.CleanName(k)).Append(':').Append(shown(audBy[k].Key, audBy[k].Value));
        }
        return sb.ToString();
    }

    // Checks and writes the general options. Returns the message to show, or null if an entry needs fixing.
    string SaveGeneral()
    {
        double overlay, awake, pulseS, cableH;
        if (!ReadNumber(cableHours, "Cable reminder", out cableH) || !ReadNumber(overlaySec, "Switch note", out overlay) || !ReadNumber(keepAwake, "Keep awake", out awake) || !ReadNumber(pulseSec, "Charging pulse", out pulseS)) return null;
        int level;
        if (!int.TryParse(chargedLevel.Text.Trim(), out level) || level < 1 || level > 100) { ShowStatus("Charged level: a whole number from 1 to 100.", true); chargedLevel.Focus(); return null; }
        var low = new List<int>();
        foreach (string part in lowBattery.Text.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int n;
            if (!int.TryParse(part.Trim(), out n) || n < 1 || n > 99) { ShowStatus("Low-battery warnings: whole numbers from 1 to 99.", true); lowBattery.Focus(); return null; }
            low.Add(n);
        }
        string path = a.ConfigPath;
        Config.Load(path);   // creates the file if it is missing
        Config.SaveSetting(path, "default", defaultMode.SelectedIndex > 0 ? (string)defaultMode.SelectedItem : "");
        Config.SaveSetting(path, "low_battery", string.Join(", ", low.ConvertAll(delegate(int n) { return n.ToString(); }).ToArray()));
        Config.SaveSetting(path, "overlay_seconds", Num(overlay));
        Config.SaveSetting(path, "overlay_position", Corners[Math.Max(0, overlayPos.SelectedIndex)]);
        Config.SaveSetting(path, "keep_awake_minutes", Num(awake));
        Config.SaveSetting(path, "charge_pulse_seconds", Num(pulseS));
        Config.SaveSetting(path, "charged_notice", chargedNotice.Checked ? "on" : "off");
        Config.SaveSetting(path, "charged_level", level.ToString());
        Config.SaveSetting(path, "cable_reminder_hours", Num(cableH));
        Config.SaveSetting(path, "note_gg", noteGg.Checked ? "on" : "off");
        Config.SaveSetting(path, "note_ghub", noteGhub.Checked ? "on" : "off");
        if (autoStart.Checked != autoStartWas) a.SetAutoStart(autoStart.Checked);
        return "Saved";
    }

    // The same for the widget's options.
    string SaveWidget()
    {
        int opacity;
        if (!int.TryParse(widgetOpacity.Text.Trim(), out opacity) || opacity < 30 || opacity > 100) { ShowStatus("Opacity: a whole number from 30 to 100.", true); widgetOpacity.Focus(); return null; }
        string path = a.ConfigPath;
        Config.Load(path);   // creates the file if it is missing
        var c = new Config(); ReadWidget(c);
        var devs = c.WidgetDeviceOrder.ConvertAll(delegate(int i) { return Config.WidgetDeviceNames[i]; });
        var aud = c.WidgetAudioOrder.ConvertAll(delegate(int i) { return Config.WidgetAudioNames[i]; });
        if ((c.WidgetAudio & 128) != 0) aud.Add(Config.WidgetAudioNames[7]);
        Config.SaveSetting(path, "widget_layout", c.WidgetLayout);
        Config.SaveSetting(path, "widget_mode", c.WidgetMode ? "on" : "off");
        Config.SaveSetting(path, "widget_devices", string.Join(", ", devs.ToArray()));
        Config.SaveSetting(path, "widget_details", Config.MaskText(c.WidgetDetails, Config.WidgetDetailNames));
        Config.SaveSetting(path, "widget_audio", string.Join(", ", aud.ToArray()));
        var by = new List<string>();
        foreach (KeyValuePair<string, KeyValuePair<int, List<int>>> own in c.AudioBy)
        {
            var on = own.Value.Value.FindAll(delegate(int i) { return (own.Value.Key >> i & 1) != 0; }).ConvertAll(delegate(int i) { return Config.WidgetAudioNames[i]; });
            by.Add(Config.CleanName(own.Key) + " -> " + (on.Count > 0 ? string.Join(", ", on.ToArray()) : "none"));
        }
        Config.SaveSetting(path, "widget_audio_by_device", string.Join("; ", by.ToArray()));
        // A name is kept only where it differs from the automatic one.
        var named = new List<string>();
        foreach (KeyValuePair<string, TextBox> n in outNames)
        {
            string name = n.Value.Text.Trim().Replace(";", ",").Replace("=", "-").Replace("->", "-");
            if (name.Length > 0 && name != Config.ShortOutput(n.Key)) named.Add(Config.CleanName(n.Key) + " -> " + name);
        }
        foreach (KeyValuePair<string, string> n in otherOutNames) named.Add(n.Key + " -> " + n.Value);
        Config.SaveSetting(path, "output_names", string.Join("; ", named.ToArray()));
        // The order as listed; devices that were in it before and are not there now keep their places among the others.
        List<string> order = Config.MergeOrder(a.Cfg().OutputOrder, outNames.ConvertAll(delegate(KeyValuePair<string, TextBox> n) { return n.Key; }));
        Config.SaveSetting(path, "output_order", string.Join("; ", order.ToArray()));
        // Hidden: those switched off here, and those hidden before that are not there now.
        var hidden = new List<string>();
        foreach (KeyValuePair<string, Pill> l in outListed) if (!l.Value.Checked) hidden.Add(Config.CleanName(l.Key));
        foreach (string was in a.Cfg().OutputHidden) if (!outListed.ContainsKey(was) && !hidden.Contains(was)) hidden.Add(was);
        Config.SaveSetting(path, "output_hidden", string.Join("; ", hidden.ToArray()));
        Config.SaveSetting(path, "widget_opacity", opacity.ToString());
        Config.SaveSetting(path, "widget_on_top", widgetTop.Checked ? "on" : "off");
        Config.SaveSetting(path, "widget_lock", widgetLock.Checked ? "on" : "off");
        Config.SaveSetting(path, "widget_snap", widgetSnap.Checked ? "on" : "off");
        Config.SaveSetting(path, "widget_hide_in_games", widgetHide.Checked ? "on" : "off");
        return "Saved";
    }

    // Checks and writes the profile names, the Windows key lock and the modes. Returns the message to show, or null if an entry needs fixing.
    string SaveModes()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ModeRow m in modes)
        {
            string n = m.Name.Text.Trim();
            if (n.Length == 0 || n.IndexOf('=') >= 0 || "#;[".IndexOf(n[0]) >= 0) { ShowStatus("Each mode needs a name without = (not starting with # ; or [).", true); m.Name.Focus(); return null; }
            if (!names.Add(n)) { ShowStatus("Two modes are called " + n + ".", true); m.Name.Focus(); return null; }
        }
        for (int i = 0; i < 3; i++)
            if (kbNames[i].Text.Trim().Length == 0) { ShowStatus("Each keyboard profile needs a name.", true); kbNames[i].Focus(); return null; }

        string path = a.ConfigPath;
        Config old = Config.Load(path);   // the games and default as they are on disk now; also creates the file if it is missing
        var c = new Config();
        foreach (ModeRow m in modes) { var mode = new Mode(); mode.Name = m.Name.Text.Trim(); mode.Kb = m.Kb.SelectedIndex; mode.Mouse = m.Slot; mode.Light = m.Light; mode.Output = m.Output; c.Modes.Add(mode); }
        // Games and the default name their mode, so carry each over to its mode's new name or position. A game whose mode was removed goes too.
        int dropped = 0;
        foreach (KeyValuePair<string, int> g in old.Games)
        {
            int was = g.Value - 1;
            int now = modes.FindIndex(delegate(ModeRow r) { return r.OrigIndex == was; });
            if (now >= 0) c.Games.Add(new KeyValuePair<string, int>(g.Key, now + 1)); else dropped++;
        }
        int def = modes.FindIndex(delegate(ModeRow r) { return r.OrigIndex == old.DefaultMode && old.DefaultMode >= 0; });
        Config.SaveSetting(path, "default", def >= 0 ? c.Modes[def].Name : "");
        var locked = new List<string>();
        for (int i = 0; i < 3; i++) if (winLock[i].Checked) locked.Add((i + 1).ToString());
        Config.SaveSetting(path, "win_lock", string.Join(", ", locked.ToArray()));
        for (int i = 0; i < 3; i++) Config.SaveSetting(path, "name" + (i + 1), kbNames[i].Text.Trim());
        c.LostGames = old.LostGames;
        c.SaveModes(path);
        c.SaveGames(path);
        // Say what the save changed in each mode, so that a value that moved by accident is seen at once.
        var changes = new List<string>();
        for (int i = 0; i < modes.Count; i++)
        {
            int was = modes[i].OrigIndex;
            if (was < 0 || was >= old.Modes.Count) continue;
            Mode before = old.Modes[was], after = c.Modes[i];
            if (before.Kb != after.Kb) changes.Add(after.Name + " keyboard " + (before.Kb > 0 ? old.KbName(before.Kb) : "unchanged") + " → " + (after.Kb > 0 ? kbNames[after.Kb - 1].Text.Trim() : "unchanged"));
            if (!Config.SameDevice(before.Output, after.Output)) changes.Add(after.Name + " audio output " + (before.Output.Length > 0 ? Config.ShortOutput(before.Output) : "unchanged") + " → " + (after.Output.Length > 0 ? Config.ShortOutput(after.Output) : "unchanged"));
            if (before.Light != after.Light) changes.Add(after.Name + " backlight " + LightName(before.Light) + " → " + LightName(after.Light));
            if (before.Mouse != after.Mouse) changes.Add(after.Name + " mouse " + (before.Mouse > 0 ? "slot " + before.Mouse : "unchanged") + " → " + (after.Mouse > 0 ? "slot " + after.Mouse : "unchanged"));
        }
        return "Saved" + (changes.Count > 0 ? ": " + string.Join("; ", changes.ToArray()) : "") + (dropped == 0 ? "" : ". Removed " + dropped + (dropped == 1 ? " game" : " games") + " that used a deleted mode.");
    }
}
