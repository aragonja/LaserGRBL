// Two Trees TTS-5S Pro additions for LaserGRBL (GPLv3, same as LaserGRBL).
// Plate view on the main screen (replaces the 3D preview while on): the bed, the work material and the loaded
// design. Drag the design to move it, drag a handle to resize it, or type exact values. In live mode the laser
// head (laser OFF) follows the middle of the design while you drag. "Apply to job" rewrites the X/Y coordinates
// of the G-code and reloads it.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LaserGRBL
{
	internal class PlatePanel : UserControl
	{
		private static PlatePanel instance;
		private static Control previewCtl;

		public static bool IsOn { get { return instance != null && instance.Visible; } }
		public static event EventHandler StateChanged;

		public static void Attach(Form form, GrblCore c)
		{
			Control[] f = form.Controls.Find("PreviewForm", true);
			if (f.Length == 0 || f[0].Parent == null) return;
			previewCtl = f[0];
			instance = new PlatePanel(c);
			instance.Dock = DockStyle.Fill;
			instance.Visible = false;
			previewCtl.Parent.Controls.Add(instance);
			instance.SetOn(true);   // the plate view is the main screen, every start
		}

		public static Control Instance { get { return instance; } }
		public static bool HasDesign { get { return instance != null && instance.hasDesign; } }
		public static string SelectedKind { get { return instance == null ? "" : instance.matSelected ? "material" : instance.designSelected ? "design" : ""; } }
		public static void SelectKind(string kind)
		{
			if (instance == null) return;
			instance.designSelected = kind == "design" && instance.hasDesign;
			instance.matSelected = kind == "material" && WorkMaterial.Has;
			instance.canvas.Invalidate();
		}
		public static void DeleteSelected() { if (instance == null) return; if (instance.matSelected) instance.DeleteMaterial(); else if (instance.designSelected) instance.DeleteDesign(); }
		public static int ItemCount { get { return instance == null || !instance.hasDesign ? 0 : instance.slots.Count; } }
		public static int ActiveIndex { get { return instance == null ? 0 : instance.activeIdx; } }
		public static string ItemName(int i)
		{
			if (instance == null || i < 0 || i >= instance.slots.Count) return "";
			return i == instance.activeIdx ? instance.activeName : instance.slots[i].Name;
		}
		public static string ItemSummary(int i)
		{
			if (instance == null || i < 0 || i >= instance.slots.Count) return "";
			RectangleF r = i == instance.activeIdx ? instance.rect : instance.slots[i].Rect;
			float a = i == instance.activeIdx ? instance.angle : instance.slots[i].Angle;
			bool fh = i == instance.activeIdx ? instance.flipH : instance.slots[i].FlipH, fv = i == instance.activeIdx ? instance.flipV : instance.slots[i].FlipV;
			return string.Format(CultureInfo.InvariantCulture, "{0:0.#} x {1:0.#} mm, {2:0.#}\u00B0{3}", r.Width, r.Height, a, (fh || fv) ? ", mirrored" : "");
		}
		public static void SelectItem(int i)
		{
			if (instance == null) return;
			if (i == instance.activeIdx) { instance.designSelected = true; instance.matSelected = false; instance.canvas.Invalidate(); }
			else instance.SelectSlot(i);
		}
		public static void ShowSection(string key) { if (instance != null) instance.SetCtx(key); }
		// the next file that loads (picture or text) is added to the plate as another design instead of replacing the current one
		public static void BeginAdd() { if (instance != null && instance.hasDesign) { instance.addNext = true; instance.addUntil = DateTime.UtcNow.AddMinutes(3); } }
		public static bool Grouped { get { return instance != null && instance.grouped; } }
		public static bool PendingApply { get { return instance != null && instance.applyDue != DateTime.MaxValue; } }
		public static void ToggleGroup()
		{
			if (instance == null) return;
			if (!instance.grouped && !(instance.hasDesign && (instance.slots.Count > 1 || WorkMaterial.Has)))
			{ MessageBox.Show("Add at least two things first (for example an image and text, or a design and the work material), then group them.", "Group"); return; }
			instance.grouped = !instance.grouped; instance.canvas.Invalidate();
		}
		// called when Start engraving is pressed: if the live laser head is following the design, switch it off and send the head home
		public static bool StopLiveForStart()
		{
			if (instance == null || instance.cbLive == null || !instance.cbLive.Checked || !instance.liveActive) return false;
			instance.cbLive.Checked = false;   // the change handler sends the head back to the work origin
			return true;
		}
		public static void Duplicate() { if (instance != null) instance.DuplicateDesign(); }
		public static void ResetZoom() { if (instance != null) instance.ResetView(); }
		public static void MaterialRectangle() { if (instance != null) instance.MaterialRect(); }
		public static void MaterialOutline() { if (instance != null) instance.StartOutline(); }
		public static string DesignTitle()
		{
			try { string last = Settings.GetObject<string>("Core.LastOpenFile", null); if (!string.IsNullOrEmpty(last)) return Path.GetFileNameWithoutExtension(last).Replace("_placed", ""); } catch { }
			return "Design";
		}
		public static string DesignSummary()
		{
			if (instance == null || !instance.hasDesign) return "";
			return string.Format(CultureInfo.InvariantCulture, "{0:0.#} x {1:0.#} mm, {2:0.#}\u00B0", instance.rect.Width, instance.rect.Height, instance.angle);
		}
		// hands the settings column to the workbench (it lives in the right-hand sidebar)
		public static Panel DetachSide()
		{
			if (instance == null) return null;
			instance.Controls.Remove(instance.side);
			instance.side.Dock = DockStyle.Fill;
			return instance.side;
		}

		public static void SaveWorkspace() { if (instance != null) instance.SaveWs(); }
		public static void OpenWorkspace() { if (instance != null) instance.OpenWs(); }

		public static void Toggle()
		{
			if (instance == null) { MessageBox.Show("The plate view could not be attached to the main window.", "Plate view"); return; }
			instance.SetOn(!instance.Visible);
		}

		private readonly GrblCore core;
		private readonly Panel canvas, side;
		private NumericUpDown nX, nY, nW, nH;
		private CheckBox cbLock, cbLive;
		private Label lblInfo, lblMat, lblEmpty;
		private NumericUpDown nMW, nMH, nMX, nMY;
		private CheckBox cbMatLock;
		private bool addNext, grouped; private DateTime addUntil = DateTime.MinValue;
		private readonly Timer tick = new Timer();

		private Brush hudBrush = new SolidBrush(Theme.Dim), textBrush = new SolidBrush(Theme.Text);
		private bool hasDesign, dirty = true, updating, noInk;
		private RectangleF orig, rect;
		private readonly List<PointF[]> strokes = new List<PointF[]>();
		private bool outsideMaterial;

		private enum Drag { None, Move, NW, N, NE, E, SE, S, SW, W, Rotate, MoveMat, ResizeMat }
		private int matHandle; private RectangleF matBounds0;
		private Drag drag = Drag.None;
		private PointF dragStartWork;
		private RectangleF dragStartRect;
		private float scale, offX, offY;
		private DateTime lastJog = DateTime.MinValue;
		private bool liveActive;
		private CheckBox cbReturn, cbAuto, cbBeam;
		private float angle;                                   // design rotation in degrees (counter-clockwise), about the design center
		private NumericUpDown nA;
		private TrackBar tbA;
		private readonly List<string> src = new List<string>(); // G-code of the file as it was opened: every placement is computed from this
		private DateTime selfLoadUntil = DateTime.MinValue;
		private DateTime applyDue = DateTime.MaxValue;
		private bool outlineBeam;
		private CheckBox cbBg, cbSim;
		private NumericUpDown nLine, nSpot;
		private Label lblSim;
		private Bitmap simBmp;          // the design redrawn as separate scan lines at the chosen spacing / spot size
		private bool simDirty = true;
		private float srcK = 1f, detSpacing;
		private float zoom = 1f, panX, panY;                    // view: scroll to zoom, middle-drag to pan
		private bool panning, designSelected;
		private Point panFrom; private PointF pan0, matLast;
		private Bitmap designBmp;      // the design drawn once as a picture (power = brightness), shown scaled / rotated
		private float maxS = 1;
		private bool matSelected, havePending;
		private RectangleF pendRect;
		private float pendAngle;

		// every design on the plate is an Item. The selected one lives in the fields above; the entry for it in "slots" is null.
		private class Item
		{
			public string Name = "Design";
			public List<string> Src = new List<string>();
			public List<PointF[]> Strokes = new List<PointF[]>();
			public RectangleF Orig, Rect;
			public float Angle, SrcK = 1f, MaxS = 1;
			public Bitmap Bmp;
			public bool NoInk, FlipH, FlipV;
			public PointF Ctr { get { return new PointF(Rect.X + Rect.Width / 2, Rect.Y + Rect.Height / 2); } }
			public void Dispose() { if (Bmp != null) { Bmp.Dispose(); Bmp = null; } }
		}
		private readonly List<Item> slots = new List<Item>();
		private int activeIdx;
		private string activeName = "Design", pendName, selfPath;
		private bool flipH, flipV, quiet, pendFlipH, pendFlipV;
		private CheckBox cbFlipH, cbFlipV;
		private readonly List<Item> pendExtra = new List<Item>();

		private Item ReadFields()
		{
			Item it = new Item();
			it.Name = activeName; it.Src.AddRange(src); it.Strokes.AddRange(strokes);
			it.Orig = orig; it.Rect = rect; it.Angle = angle; it.SrcK = srcK; it.MaxS = maxS; it.Bmp = designBmp; it.NoInk = noInk; it.FlipH = flipH; it.FlipV = flipV;
			return it;
		}

		private void WriteFields(Item it)
		{
			activeName = it.Name; src.Clear(); src.AddRange(it.Src); strokes.Clear(); strokes.AddRange(it.Strokes);
			orig = it.Orig; rect = it.Rect; angle = it.Angle; srcK = it.SrcK; maxS = it.MaxS; designBmp = it.Bmp; noInk = it.NoInk; flipH = it.FlipH; flipV = it.FlipV;
			if (simBmp != null) { simBmp.Dispose(); simBmp = null; }
			simDirty = true;
			if (cbFlipH != null) { cbFlipH.Checked = flipH; cbFlipV.Checked = flipV; }
		}

		private void SelectSlot(int i)
		{
			if (i < 0 || i >= slots.Count || i == activeIdx || slots[i] == null) return;
			slots[activeIdx] = ReadFields();
			Item it = slots[i]; slots[i] = null; activeIdx = i;
			designBmp = null;   // now owned by the entry we just stored
			WriteFields(it);
			designSelected = true; matSelected = false;
			Sync(false);
		}

		private int HitOther(PointF w)
		{
			for (int i = slots.Count - 1; i >= 0; i--)
			{
				Item o = slots[i]; if (o == null) continue;
				PointF c = o.Ctr; PointF d = Rot(new PointF(w.X - c.X, w.Y - c.Y), -o.Angle);
				if (d.X >= -o.Rect.Width / 2 && d.X <= o.Rect.Width / 2 && d.Y >= -o.Rect.Height / 2 && d.Y <= o.Rect.Height / 2) return i;
			}
			return -1;
		}

		private PointF[] ItemCorners(Item o)
		{
			PointF c = o.Ctr; RectangleF r = o.Rect;
			PointF[] q = { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom) };
			for (int i = 0; i < 4; i++) { PointF d = Rot(new PointF(q[i].X - c.X, q[i].Y - c.Y), o.Angle); q[i] = new PointF(c.X + d.X, c.Y + d.Y); }
			return q;
		}

		private void DisposeSlots()
		{
			foreach (Item o in slots) if (o != null) o.Dispose();
			slots.Clear(); activeIdx = 0;
		}

		// adds a design that comes from G-code text (workspace) without disturbing the selected one
		private void AddSlot(Item x)
		{
			Item cur = ReadFields(); designBmp = null;
			float ds = detSpacing; Item made = null;
			src.Clear(); src.AddRange(x.Src); strokes.Clear(); quiet = true;
			try { if (LoadDesign(src)) { BuildBitmap(src); made = ReadFields(); made.Rect = x.Rect; made.Angle = x.Angle; made.FlipH = x.FlipH; made.FlipV = x.FlipV; made.Name = x.Name; designBmp = null; } } catch { }
			quiet = false; detSpacing = ds;
			WriteFields(cur);
			if (made != null) slots.Add(made);
		}

		private bool IsSelfFile()
		{
			if (selfPath == null) return false;
			try { string lo = Settings.GetObject<string>("Core.LastOpenFile", null); return lo != null && string.Equals(lo, selfPath, StringComparison.OrdinalIgnoreCase); } catch { return false; }
		}

		private PlatePanel(GrblCore c)
		{
			core = c;
			Font = Theme.Small;
			BackColor = Theme.Panel;
			ForeColor = Theme.Text;

			side = new Panel(); side.Name = "roomy"; side.Dock = DockStyle.Right; side.Width = 280; side.AutoScroll = true; side.BackColor = BackColor;
			canvas = new DoubleBufferedPanel(); canvas.Dock = DockStyle.Fill; canvas.BackColor = Theme.Canvas;
			Controls.Add(canvas); Controls.Add(side);
			canvas.Paint += PaintCanvas;
			canvas.MouseDoubleClick += CanvasDouble; canvas.MouseWheel += CanvasWheel; canvas.MouseEnter += delegate { if (Form.ActiveForm == FindForm()) canvas.Focus(); }; canvas.MouseDown += CanvasDown; canvas.MouseMove += CanvasMove; canvas.MouseUp += CanvasUp;
			canvas.Resize += delegate { canvas.Invalidate(); };

			lblEmpty = new Label(); lblEmpty.Text = "Load a file (File > Open) to place it on the plate."; lblEmpty.AutoSize = true; lblEmpty.ForeColor = Theme.Dim; lblEmpty.BackColor = Color.Transparent;
			lblEmpty.Location = new Point(14, 12); canvas.Controls.Add(lblEmpty);

			BuildSide();
			Theme.Style(side);
			lblEmpty.ForeColor = Theme.Dim;
			Theme.Changed += delegate { ApplyTheme(); };

			core.OnFileLoaded += delegate { dirty = true; };
			WorkArea.Changed += delegate { Redraw(); };
			WorkMaterial.Changed += delegate { Redraw(); OutlineBeamCheck(); };
			tick.Interval = 200;
			tick.Tick += delegate { if (Workbench.Starting) return; if (dirty && !WorkArea.Busy) ReloadIfNeeded(); UpdateMatLabel(); UpdateSimLabel(); AutoApplyTick(); canvas.Invalidate(); };
		}

		private void ApplyTheme()
		{
			if (IsHandleCreated && InvokeRequired) { try { BeginInvoke(new Action(ApplyTheme)); } catch { } return; }
			BackColor = Theme.Panel; ForeColor = Theme.Text; canvas.BackColor = Theme.Canvas; lblEmpty.ForeColor = Theme.Dim;
			hudBrush.Dispose(); textBrush.Dispose(); hudBrush = new SolidBrush(Theme.Dim); textBrush = new SolidBrush(Theme.Text);
			Theme.Style(side);
			canvas.Invalidate();
		}

		private void Redraw() { if (IsHandleCreated && InvokeRequired) { try { BeginInvoke(new Action(Redraw)); } catch { } return; } Sync(false); }

		private void SetOn(bool on)
		{
			Visible = on;
			if (previewCtl != null) previewCtl.Visible = !on;
			if (on) { BringToFront(); ReloadIfNeeded(); tick.Start(); }
			else { tick.Stop(); }
			if (StateChanged != null) StateChanged(null, EventArgs.Empty);
		}

		// ------------------------------------------------------------ side column

		private int y;
		private Label AddLabel(string s, bool bold = false, int h = 20)
		{
			h = (int)(h * 1.3f);
			Label l = new Label(); l.Text = s; l.Location = new Point(8, y); l.Size = new Size(300, h);
			if (bold) l.Font = new Font(Font, FontStyle.Bold);
			host.Controls.Add(l); y += h + 4; return l;
		}
		private NumericUpDown Num(string label)
		{
			Label l = new Label(); l.Text = label; l.Location = new Point(8, y + 5); l.Size = new Size(112, 24); host.Controls.Add(l);
			NumericUpDown n = new NumericUpDown(); n.DecimalPlaces = 1; n.Minimum = -3000; n.Maximum = 3000; n.Increment = 1;
			n.Location = new Point(124, y); n.Size = new Size(116, 30); host.Controls.Add(n);
			Label mm = new Label(); mm.Text = "mm"; mm.Location = new Point(248, y + 5); mm.Size = new Size(50, 24); host.Controls.Add(mm);
			y += 40; return n;
		}

		private static string BtnIcon(string t)
		{
			t = t.ToLowerInvariant();
			if (t.StartsWith("rotate")) return "rotate";
			if (t.StartsWith("center")) return "grid";
			if (t.StartsWith("fit")) return "zoom";
			if (t.StartsWith("bottom")) return "home";
			if (t.StartsWith("reset") || t.StartsWith("undo")) return "rotate";
			if (t.StartsWith("duplicate")) return "copy";
			if (t.StartsWith("delete")) return "trash";
			if (t.StartsWith("apply") || t.StartsWith("finish")) return "check";
			if (t.StartsWith("open the setup")) return "help";
			if (t.StartsWith("rectangle")) return "board";
			if (t.StartsWith("outline")) return "pen";
			if (t.StartsWith("add point")) return "plus";
			if (t.StartsWith("trace")) return "trace";
			return "";
		}

		private Button Btn(string text, int col, Action a, int width = 146)
		{
			TileButton b = new TileButton(); b.Compact = true; b.Icon = BtnIcon(text); b.Text = text; b.Size = new Size(width, 42);
			if (text.StartsWith("Apply")) b.Kind = "primary";
			else if (text.StartsWith("Delete")) b.Kind = "danger";
			b.Location = new Point(8 + col * 154, y); b.Click += delegate { a(); }; host.Controls.Add(b); return b;
		}

		private void Section(string title)
		{
			y += 10;
			Label l = AddLabel(title, true, 18); l.Tag = "h";
			Panel ln = new Panel(); ln.Tag = "line"; ln.Location = new Point(8, y); ln.Size = new Size(300, 1); host.Controls.Add(ln); y += 9;
		}

		private Label Hint(string text, int h) { Label l = AddLabel(text, false, h); l.Tag = "dim"; return l; }

		private CheckBox Check(string text, string key, bool def, Action<bool> after)
		{
			CheckBox c = new CheckBox(); c.Text = text; c.Location = new Point(8, y); c.Size = new Size(304, 28);
			bool v = def;
			if (key != null) { try { v = Settings.GetObject<bool>(key, def); } catch { v = def; } }
			c.Checked = v;
			c.Click += delegate { if (key != null) { try { Settings.SetObject(key, c.Checked); } catch { } } if (after != null) after(c.Checked); };
			host.Controls.Add(c); y += 34; return c;
		}

		// ------------------------------------------------------------ side column: sections that show only for the tool in use

		private Control host;
		private readonly Dictionary<string, Panel> sec = new Dictionary<string, Panel>();
		private string ctxKey = "intro";
		private Label lblHead, lblHeadSub;

		private Panel BeginSection(string key, string title)
		{
			Panel p = new Panel(); p.Size = new Size(316, 40); p.Visible = false; side.Controls.Add(p); sec[key] = p; host = p; y = 0;
			if (title != null)
			{
				string ic = "gear";
				switch (key) { case "intro": ic = "help"; break; case "live": ic = "focus"; break; case "pos": ic = "grid"; break; case "rot": ic = "rotate"; break; case "img": ic = "image"; break; case "arr": ic = "layers"; break; case "job": ic = "play"; break; case "mat": ic = "board"; break; case "sim": ic = "lines"; break; }
				y = 14; IconHeading hd = new IconHeading(ic, title); hd.Location = new Point(8, y); hd.Size = new Size(300, 34); p.Controls.Add(hd); y += 44;
			}
			return p;
		}
		private void EndSection() { host.Height = y + 16; host = side; }

		private void SetCtx(string key)
		{
			ctxKey = key;
			string[] keys;
			switch (key)
			{
				case "design": keys = new[] { "head", "live", "pos", "rot", "img", "arr", "job" }; break;
				case "material": keys = new[] { "head", "mat" }; break;
				case "spacing": keys = new[] { "head", "sim" }; break;
				default: keys = new[] { "head", "intro", "job" }; break;
			}
			foreach (Panel p in sec.Values) p.Visible = false;
			int yy = 0;
			foreach (string k in keys) { Panel p = sec[k]; p.Location = new Point(0, yy); p.Visible = true; yy += p.Height; }
			string t, sub;
			switch (key)
			{
				case "design": t = "Design"; sub = "Drag it on the plate, or type exact numbers below."; break;
				case "material": t = "Work material"; sub = "The piece you are engraving on. Your design should stay inside it."; break;
				case "spacing": t = "Line spacing"; sub = "See how the scan lines will look when the laser engraves."; break;
				default: t = "Getting started"; sub = "Add an image or text with the buttons on the left."; break;
			}
			lblHead.Text = t; lblHeadSub.Text = sub;
			side.AutoScrollPosition = new Point(0, 0);
		}

		private void BuildSide()
		{
			host = side;
			// ---------------------------------------------------------------- header (always shown)
			BeginSection("head", null);
			lblHead = AddLabel("", false, 26); lblHead.Tag = "title"; lblHead.Location = new Point(8, 10);
			lblHeadSub = AddLabel("", false, 40); lblHeadSub.Tag = "dim"; y += 4;
			EndSection();

			// ---------------------------------------------------------------- nothing placed yet
			BeginSection("intro", "FIRST STEPS");
			Hint("1. Connect the laser and set the work area.\n2. Click Material to draw the piece you engrave on.\n3. Click Image or Text to add your design.\n4. Click anything on the plate to change it.", 88);
			Btn("Open the setup guide", 0, delegate { Workbench.ShowGuide(); }, 300); y += 46;
			EndSection();

			// ---------------------------------------------------------------- live laser head
			BeginSection("live", "SEE WHERE IT WILL BURN");
			cbLive = Check("Live laser head follows the design", "TTS5S.Live", true, null);
			liveActive = cbLive.Checked;
			cbLive.CheckedChanged += delegate
			{
				if (!cbLive.Checked) { if (liveActive) { liveActive = false; HomeHead(); } return; }
				liveActive = true; LiveJog(true);   // the head only moves once the work area is calibrated, always inside its limits
			};
			Hint("The laser head moves over your piece to the middle of the design as you drag it, so you can check the spot on the real material. Turn on Focus beam (left) to see a weak dot.", 76);
			EndSection();

			// ---------------------------------------------------------------- position, size
			BeginSection("pos", "POSITION & SIZE");
			nX = Num("Center X"); nY = Num("Center Y"); nW = Num("Width"); nH = Num("Height");
			nX.ValueChanged += delegate { if (!updating) { rect.X = (float)nX.Value - rect.Width / 2; Sync(true); } };
			nY.ValueChanged += delegate { if (!updating) { rect.Y = (float)nY.Value - rect.Height / 2; Sync(true); } };
			nW.ValueChanged += delegate { if (updating || nW.Value < 1 || !hasDesign) return; float w = (float)nW.Value; SetSize(w, cbLock.Checked ? w * orig.Height / orig.Width : rect.Height); };
			nH.ValueChanged += delegate { if (updating || nH.Value < 1 || !hasDesign) return; float h = (float)nH.Value; SetSize(cbLock.Checked ? h * orig.Width / orig.Height : rect.Width, h); };
			cbLock = new CheckBox(); cbLock.Text = "Keep proportions"; cbLock.Checked = true; cbLock.Location = new Point(8, y); cbLock.Size = new Size(300, 28); host.Controls.Add(cbLock); y += 36;
			EndSection();

			// ---------------------------------------------------------------- rotation
			BeginSection("rot", "ROTATION");
			Label la = new Label(); la.Text = "Angle"; la.Location = new Point(8, y + 5); la.Size = new Size(112, 24); host.Controls.Add(la);
			nA = new NumericUpDown(); nA.DecimalPlaces = 1; nA.Minimum = -180; nA.Maximum = 180; nA.Increment = 1; nA.Location = new Point(124, y); nA.Size = new Size(116, 30); host.Controls.Add(nA);
			Label lad = new Label(); lad.Text = "deg"; lad.Location = new Point(248, y + 5); lad.Size = new Size(50, 24); host.Controls.Add(lad); y += 40;
			tbA = new TrackBar(); tbA.Minimum = -180; tbA.Maximum = 180; tbA.TickFrequency = 45; tbA.AutoSize = false; tbA.Location = new Point(8, y); tbA.Size = new Size(300, 36); host.Controls.Add(tbA); y += 42;
			nA.ValueChanged += delegate { if (updating || !hasDesign) return; angle = (float)nA.Value; Sync(true); };
			tbA.ValueChanged += delegate { if (updating || !hasDesign) return; angle = tbA.Value; Sync(true); };
			Btn("Rotate -90", 0, delegate { if (hasDesign) { angle = NormAngle(angle - 90); Sync(true); } }); Btn("Rotate +90", 1, delegate { if (hasDesign) { angle = NormAngle(angle + 90); Sync(true); } }); y += 46;
			Hint("Or drag the green dot above the design. Hold Ctrl to snap to 15\u00B0.", 30);
			EndSection();

			// ---------------------------------------------------------------- image
			BeginSection("img", "IMAGE");
			cbFlipH = Check("Mirror left to right (horizontal)", null, false, delegate (bool on) { flipH = on; simDirty = true; canvas.Invalidate(); QueueApply(); Sync(false); });
			cbFlipV = Check("Mirror top to bottom (vertical)", null, false, delegate (bool on) { flipV = on; simDirty = true; canvas.Invalidate(); QueueApply(); Sync(false); });
			Hint("Flips the picture like a mirror. Handy for engraving the back of glass or acrylic. Each design has its own setting.", 44);
			EndSection();

			// ---------------------------------------------------------------- arrange
			BeginSection("arr", "ARRANGE");
			Btn("Center on plate", 0, CenterOnPlate); Btn("Center on material", 1, CenterOnMaterial); y += 46;
			Btn("Fit to plate", 0, delegate { FitTo(PlateOnly()); }); Btn("Fit to material", 1, delegate { RectangleF b = WorkMaterial.BoundsWork(core.WorkingOffset); if (WorkMaterial.Has) FitTo(b); else NoMaterial(); }); y += 46;
			Btn("Bottom-left of plate", 0, delegate { if (!hasDesign) return; RectangleF p = PlateOnly(), rb = RotBox(); rect.X += p.X - rb.X; rect.Y += p.Y - rb.Y; Sync(true); }); Btn("Reset", 1, delegate { if (!hasDesign) return; rect = orig; angle = 0; Sync(true); }); y += 46;
			Btn("Duplicate...", 0, DuplicateDesign); Btn("Delete design", 1, DeleteDesign); y += 46;
			lblInfo = AddLabel("", false, 70); lblInfo.Tag = "dim"; y += 2;
			EndSection();

			// ---------------------------------------------------------------- job options
			BeginSection("job", "JOB OPTIONS");
			cbAuto = Check("Apply changes to the job automatically", "TTS5S.AutoApply", true, delegate (bool on) { if (on && hasDesign) QueueApply(); });
			cbBg = Check("Remove image background", "TTS5S.RemoveBg", true, delegate (bool on) { if (hasDesign) QueueApply(); });
			cbReturn = Check("Return to work origin after the job", null, LaserExtras.ReturnToOrigin, delegate (bool on) { LaserExtras.ReturnToOrigin = on; });
			LaserExtras.ReturnChanged += delegate { cbReturn.Checked = LaserExtras.ReturnToOrigin; };
			y += 4;
			Btn("Apply to job now", 0, ApplyToJob, 300); y += 46;
			EndSection();

			// ---------------------------------------------------------------- work material
			BeginSection("mat", "DRAW THE MATERIAL");
			Btn("Rectangle...", 0, MaterialRect); Btn("Outline (gamepad)", 1, StartOutline); y += 46;
			Btn("Add point here", 0, delegate { AddPointHere(); }); Btn("Undo point", 1, WorkMaterial.Undo); y += 46;
			Btn("Finish outline", 0, FinishOutline); Btn("Delete material", 1, DeleteMaterial); y += 46;
			AddLabel("Size and position of the material", false, 20).Tag = "dim";
			nMW = Num("Width"); nMH = Num("Height"); nMX = Num("Center X"); nMY = Num("Center Y");
			foreach (NumericUpDown mn in new[] { nMW, nMH }) { mn.Minimum = 1; mn.Maximum = 3000; }
			cbMatLock = new CheckBox(); cbMatLock.Text = "Keep proportions"; cbMatLock.Location = new Point(8, y); cbMatLock.Size = new Size(300, 28); host.Controls.Add(cbMatLock); y += 36;
			nMW.ValueChanged += delegate
			{
				if (updating || !WorkMaterial.Has) return;
				RectangleF b = WorkMaterial.BoundsWork(core.WorkingOffset); if (b.Width < 0.01f) return;
				float nw = (float)nMW.Value, nh = cbMatLock.Checked ? nw * b.Height / b.Width : b.Height;
				WorkMaterial.Resize(nw, nh); WorkMaterial.Commit();
			};
			nMH.ValueChanged += delegate
			{
				if (updating || !WorkMaterial.Has) return;
				RectangleF b = WorkMaterial.BoundsWork(core.WorkingOffset); if (b.Height < 0.01f) return;
				float nh = (float)nMH.Value, nw = cbMatLock.Checked ? nh * b.Width / b.Height : b.Width;
				WorkMaterial.Resize(nw, nh); WorkMaterial.Commit();
			};
			nMX.ValueChanged += delegate
			{
				if (updating || !WorkMaterial.Has) return;
				RectangleF b = WorkMaterial.BoundsWork(core.WorkingOffset);
				WorkMaterial.Translate((float)nMX.Value - (b.Left + b.Width / 2), 0); WorkMaterial.Commit();
			};
			nMY.ValueChanged += delegate
			{
				if (updating || !WorkMaterial.Has) return;
				RectangleF b = WorkMaterial.BoundsWork(core.WorkingOffset);
				WorkMaterial.Translate(0, (float)nMY.Value - (b.Top + b.Height / 2)); WorkMaterial.Commit();
			};
			cbBeam = Check("Laser on (low power) while outlining", "TTS5S.OutlineBeam", true, null);
			lblMat = AddLabel("", false, 56); lblMat.Tag = "dim"; y += 2;
			Btn("Trace outline (min power)", 0, LaserExtras.TraceMaterial, 300); y += 46;
			EndSection();

			// ---------------------------------------------------------------- line spacing preview
			BeginSection("sim", "SCAN LINE PREVIEW");
			cbSim = new CheckBox(); cbSim.Text = "Show the engraving as scan lines"; cbSim.Location = new Point(8, y); cbSim.Size = new Size(304, 28);
			cbSim.CheckedChanged += delegate { simDirty = true; canvas.Invalidate(); };
			host.Controls.Add(cbSim); y += 36;
			nLine = Num("Line spacing"); nSpot = Num("Spot size");
			foreach (NumericUpDown nn in new[] { nLine, nSpot }) { nn.DecimalPlaces = 2; nn.Increment = 0.01m; nn.Maximum = 2m; nn.Minimum = 0.02m; }
			nLine.Value = 0.10m;
			try { nSpot.Value = (decimal)Math.Max(0.02f, Math.Min(2f, Settings.GetObject<float>("TTS5S.SpotMm", 0.1f))); } catch { nSpot.Value = 0.10m; }
			nLine.ValueChanged += delegate { simDirty = true; if (cbSim.Checked) canvas.Invalidate(); };
			nSpot.ValueChanged += delegate { try { Settings.SetObject("TTS5S.SpotMm", (float)nSpot.Value); } catch { } simDirty = true; if (cbSim.Checked) canvas.Invalidate(); };
			Btn("0.05 mm", 0, delegate { nLine.Value = 0.05m; cbSim.Checked = true; }); Btn("0.10 mm", 1, delegate { nLine.Value = 0.10m; cbSim.Checked = true; }); y += 46;
			Btn("0.20 mm", 0, delegate { nLine.Value = 0.20m; cbSim.Checked = true; }); Btn("0.30 mm", 1, delegate { nLine.Value = 0.30m; cbSim.Checked = true; }); y += 46;
			lblSim = AddLabel("", false, 96); lblSim.Tag = "dim"; y += 4;
			EndSection();

			SetCtx("intro");
		}

		private static float NormAngle(float a) { while (a > 180) a -= 360; while (a <= -180) a += 360; return a; }
		private static PointF Rot(PointF v, float deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), sn = Math.Sin(a); return new PointF((float)(v.X * c - v.Y * sn), (float)(v.X * sn + v.Y * c)); }
		private PointF Ctr { get { return new PointF(rect.X + rect.Width / 2, rect.Y + rect.Height / 2); } }
		// a point given in the design's own (unrotated) frame, placed in the world
		private PointF WorldRot(float x, float y) { PointF c = Ctr; PointF d = Rot(new PointF(x - c.X, y - c.Y), angle); return new PointF(c.X + d.X, c.Y + d.Y); }
		private PointF[] Corners() { return new[] { WorldRot(rect.Left, rect.Top), WorldRot(rect.Right, rect.Top), WorldRot(rect.Right, rect.Bottom), WorldRot(rect.Left, rect.Bottom) }; }
		private RectangleF RotBox()
		{
			float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
			foreach (PointF q in Corners()) { x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X); y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y); }
			return new RectangleF(x0, y0, x1 - x0, y1 - y0);
		}
		private void SetSize(float w, float h) { PointF c = Ctr; rect.Width = w; rect.Height = h; rect.X = c.X - w / 2; rect.Y = c.Y - h / 2; Sync(true); }

		private void StartOutline()
		{
			WorkMaterial.Start();
			if (cbBeam.Checked) { LaserExtras.SetBeam(true); outlineBeam = LaserExtras.FocusIsOn; }
		}

		private void OutlineBeamCheck()
		{
			if (IsHandleCreated && InvokeRequired) { try { BeginInvoke(new Action(OutlineBeamCheck)); } catch { } return; }
			if (outlineBeam && !WorkMaterial.Capturing) { outlineBeam = false; LaserExtras.SetBeam(false); }
		}

		// every edit schedules one reload of the job a moment later (never while a job is running)
		private void QueueApply() { if (cbAuto != null && cbAuto.Checked && hasDesign) applyDue = DateTime.UtcNow.AddMilliseconds(700); }

		private void AutoApplyTick()
		{
			if (applyDue == DateTime.MaxValue || DateTime.UtcNow < applyDue || drag != Drag.None) return;
			if (!hasDesign || core.InProgram || !core.CanLoadNewFile || WorkArea.Busy) return;
			applyDue = DateTime.MaxValue;
			ApplyToJob();
		}

		private void UpdateMatLabel()
		{
			string s;
			if (WorkMaterial.Capturing) s = "OUTLINE: move the head to a corner of the material, press A (gamepad) or Enter to add a point. X = undo, Y = finish, B = cancel. Points: " + WorkMaterial.Count;
			else if (WorkMaterial.Has) s = "Material outline set (" + WorkMaterial.Count + " points)." + (matSelected ? " SELECTED: press Delete to remove it." : " Click it on the plate to select.");
			else s = "No material set. Use Rectangle or Outline.";
			if (lblMat.Text != s) lblMat.Text = s;
			if (nMW != null && WorkMaterial.Has && !(nMW.ContainsFocus || nMH.ContainsFocus || nMX.ContainsFocus || nMY.ContainsFocus))
			{
				RectangleF mb = WorkMaterial.BoundsWork(core.WorkingOffset);
				decimal vw = (decimal)Math.Round(mb.Width, 1), vh = (decimal)Math.Round(mb.Height, 1), vx = (decimal)Math.Round(mb.Left + mb.Width / 2, 1), vy = (decimal)Math.Round(mb.Top + mb.Height / 2, 1);
				if (nMW.Value != vw || nMH.Value != vh || nMX.Value != vx || nMY.Value != vy)
				{
					updating = true;
					try { nMW.Value = Math.Max(nMW.Minimum, Math.Min(nMW.Maximum, vw)); nMH.Value = Math.Max(nMH.Minimum, Math.Min(nMH.Maximum, vh)); nMX.Value = Math.Max(nMX.Minimum, Math.Min(nMX.Maximum, vx)); nMY.Value = Math.Max(nMY.Minimum, Math.Min(nMY.Maximum, vy)); }
					finally { updating = false; }
				}
			}
			lblMat.ForeColor = WorkMaterial.Capturing ? Color.DarkOrange : Theme.Text;
		}

		private void ShowContext(Point m)
		{
			ContextMenuStrip cm = new ContextMenuStrip();
			Drag h = Hit(m);
			if (h == Drag.None && hasDesign) { int oi = HitOther(ToWork(m)); if (oi >= 0) { SelectSlot(oi); h = Hit(m); } }
			bool onMat = WorkMaterial.Has && WorkMaterial.Contains(ToWork(m), core.WorkingOffset);
			if (h != Drag.None)
			{
				cm.Items.Add("Duplicate image...", null, delegate { DuplicateDesign(); });
				cm.Items.Add("Delete design", null, delegate { DeleteDesign(); });
				ToolStripMenuItem bg = new ToolStripMenuItem("Remove image background"); bg.Checked = cbBg.Checked; bg.CheckOnClick = true;
				bg.Click += delegate { cbBg.Checked = bg.Checked; try { Settings.SetObject("TTS5S.RemoveBg", cbBg.Checked); } catch { } QueueApply(); };
				cm.Items.Add(bg);
				cm.Items.Add(new ToolStripSeparator());
				cm.Items.Add("Center on plate", null, delegate { CenterOnPlate(); });
				if (WorkMaterial.Has) cm.Items.Add("Center on material", null, delegate { CenterOnMaterial(); });
				cm.Items.Add("Fit to plate", null, delegate { FitTo(PlateOnly()); });
				if (WorkMaterial.Has) cm.Items.Add("Fit to material", null, delegate { FitTo(WorkMaterial.BoundsWork(core.WorkingOffset)); });
				cm.Items.Add("Rotate -90", null, delegate { angle = NormAngle(angle - 90); Sync(true); });
				cm.Items.Add("Rotate +90", null, delegate { angle = NormAngle(angle + 90); Sync(true); });
				cm.Items.Add("No rotation", null, delegate { angle = 0; Sync(true); });
			}
			if (onMat)
			{
				if (cm.Items.Count > 0) cm.Items.Add(new ToolStripSeparator());
				matSelected = true; canvas.Invalidate();
				cm.Items.Add("Delete work material", null, delegate { DeleteMaterial(); });
			}
			if (cm.Items.Count > 0) cm.Items.Add(new ToolStripSeparator());
			cm.Items.Add("Reset zoom", null, delegate { ResetView(); });
			cm.Show(canvas, m);
		}

		// unloads the job by loading an empty one
		private void DeleteDesign()
		{
			if (!hasDesign) return;
			if (!core.CanLoadNewFile || core.InProgram) { MessageBox.Show("Wait until the current job or load has finished.", "Delete design"); return; }
			if (MessageBox.Show(slots.Count > 1 ? "Remove the selected design from the job?\r\n(The other designs stay.)" : "Remove the design from the job?", "Delete design", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
			if (slots.Count > 1)
			{
				if (designBmp != null) { designBmp.Dispose(); designBmp = null; }
				slots.RemoveAt(activeIdx);
				int ni = Math.Min(activeIdx, slots.Count - 1);
				Item nx = slots[ni]; slots[ni] = null; activeIdx = ni; WriteFields(nx);
				designSelected = false; Sync(false);
				ApplyToJob();
				return;
			}
			try
			{
				string path = Path.Combine(Path.GetTempPath(), "empty_job.nc");
				File.WriteAllText(path, "G90 G21\r\n", new UTF8Encoding(false));
				applyDue = DateTime.MaxValue;
				core.OpenFile(path);
			}
			catch (Exception ex) { MessageBox.Show("Could not clear the job: " + ex.Message, "Delete design"); }
		}

		private void DuplicateDesign()
		{
			if (!hasDesign) { MessageBox.Show("Add an image or text first, then you can copy it.", "Duplicate"); return; }
			if (!core.CanLoadNewFile || core.InProgram) { MessageBox.Show("Wait until the current job or load has finished.", "Duplicate"); return; }
			foreach (string l in src)
			{
				string b = l; int c = b.IndexOfAny(new[] { ';', '(' }); if (c >= 0) b = b.Substring(0, c);
				if (G91.IsMatch(b)) { MessageBox.Show("This file uses relative moves, so it cannot be copied safely. Import the picture again to make copies.", "Duplicate"); return; }
			}
			int extra; float gap; int dir; bool mirH, mirV;
			using (Form f = new Form())
			{
				f.Text = "Duplicate"; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.StartPosition = FormStartPosition.CenterParent; f.MaximizeBox = false; f.MinimizeBox = false; f.ShowInTaskbar = false;
				f.ClientSize = new Size(400, 316); f.Font = Theme.UI; f.BackColor = Theme.Panel; f.ForeColor = Theme.Text;
				Label h = new Label(); h.Text = "Make copies of the design"; h.Tag = "title"; h.Location = new Point(16, 14); h.Size = new Size(368, 28);
				Label l1 = new Label(); l1.Text = "Extra copies"; l1.Location = new Point(16, 62); l1.Size = new Size(170, 24);
				NumericUpDown n1 = new NumericUpDown(); n1.Minimum = 1; n1.Maximum = 30; n1.Value = 1; n1.Location = new Point(200, 60); n1.Size = new Size(100, 26);
				Label l2 = new Label(); l2.Text = "Gap between copies (mm)"; l2.Location = new Point(16, 100); l2.Size = new Size(180, 24);
				NumericUpDown n2 = new NumericUpDown(); n2.DecimalPlaces = 1; n2.Minimum = 0; n2.Maximum = 200; n2.Value = 5; n2.Location = new Point(200, 98); n2.Size = new Size(100, 26);
				Label l3 = new Label(); l3.Text = "Place them"; l3.Location = new Point(16, 138); l3.Size = new Size(170, 24);
				ComboBox cb = new ComboBox(); cb.DropDownStyle = ComboBoxStyle.DropDownList; cb.Items.AddRange(new object[] { "To the right", "To the left", "Above", "Below" }); cb.SelectedIndex = 0; cb.Location = new Point(200, 136); cb.Size = new Size(150, 26);
				CheckBox mh = new CheckBox(); mh.Text = "Mirror the copies left to right"; mh.Location = new Point(16, 178); mh.Size = new Size(368, 26);
				CheckBox mv = new CheckBox(); mv.Text = "Mirror the copies top to bottom"; mv.Location = new Point(16, 208); mv.Size = new Size(368, 26);
				Button ok = new Button(); ok.Text = "Make copies"; ok.Tag = "primary"; ok.DialogResult = DialogResult.OK; ok.Size = new Size(150, 38); ok.Location = new Point(16, 262);
				Button no = new Button(); no.Text = "Cancel"; no.DialogResult = DialogResult.Cancel; no.Size = new Size(110, 38); no.Location = new Point(176, 262);
				f.Controls.AddRange(new Control[] { h, l1, n1, l2, n2, l3, cb, mh, mv, ok, no });
				f.AcceptButton = ok; f.CancelButton = no;
				Theme.Style(f); f.BackColor = Theme.Panel;
				if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
				extra = (int)n1.Value; gap = (float)n2.Value; dir = cb.SelectedIndex; mirH = mh.Checked; mirV = mv.Checked;
			}
			RectangleF rb = RotBox();
			float stepX = 0, stepY = 0;
			if (dir == 0) stepX = rb.Width + gap; else if (dir == 1) stepX = -(rb.Width + gap); else if (dir == 2) stepY = rb.Height + gap; else stepY = -(rb.Height + gap);
			RectangleF pl = PlateOnly();
			float gx0 = Math.Min(rb.Left, rb.Left + extra * stepX), gx1 = Math.Max(rb.Right, rb.Right + extra * stepX);
			float gy0 = Math.Min(rb.Top, rb.Top + extra * stepY), gy1 = Math.Max(rb.Bottom, rb.Bottom + extra * stepY);
			if (gx0 < pl.Left - 0.05f || gx1 > pl.Right + 0.05f || gy0 < pl.Top - 0.05f || gy1 > pl.Bottom + 0.05f)
				if (MessageBox.Show("The copies will not all fit on the plate. Make them anyway?", "Duplicate", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
			// every copy is its own design: it can be moved, resized, rotated, mirrored or deleted on its own
			for (int k = 1; k <= extra; k++)
			{
				Item c = ReadFields();
				c.Bmp = designBmp != null ? new Bitmap(designBmp) : null;
				c.Rect = new RectangleF(rect.X + k * stepX, rect.Y + k * stepY, rect.Width, rect.Height);
				c.Name = activeName + " copy " + k;
				if (mirH) c.FlipH = !c.FlipH;
				if (mirV) c.FlipV = !c.FlipV;
				slots.Add(c);
			}
			Sync(false);
			ApplyToJob();
		}

		private void DeleteMaterial() { matSelected = false; WorkMaterial.Clear(); canvas.Invalidate(); }

		// ------------------------------------------------------------ workspaces (.lgws): work area size, material outline, the design and its placement
		private static string WsDir()
		{
			string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "LaserGRBL workspaces");
			try { Directory.CreateDirectory(d); } catch { }
			return d;
		}

		private void SaveWs()
		{
			using (SaveFileDialog dlg = new SaveFileDialog())
			{
				dlg.Filter = "Laser workspace (*.lgws)|*.lgws"; dlg.InitialDirectory = WsDir(); dlg.FileName = "workspace"; dlg.DefaultExt = "lgws"; dlg.RestoreDirectory = true;
				if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
				try
				{
					CultureInfo ic = CultureInfo.InvariantCulture;
					StringBuilder sb = new StringBuilder();
					sb.Append("TTS5S-WORKSPACE 2\r\n");
					sb.AppendFormat(ic, "area={0};{1};{2}\r\n", WorkArea.SavedW, WorkArea.SavedH, WorkArea.Buffer);
					sb.Append("material=").Append(WorkMaterial.Serialize()).Append("\r\n");
					sb.Append("grouped=").Append(grouped ? "1" : "0").Append("\r\n");
					if (hasDesign)
						for (int si = 0; si < slots.Count; si++)
						{
							Item it = slots[si] ?? ReadFields();
							if (it.Src.Count == 0) continue;
							sb.Append("[item]\r\n");
							sb.Append("name=").Append((it.Name ?? "Design").Replace("\r", " ").Replace("\n", " ")).Append("\r\n");
							sb.AppendFormat(ic, "rect={0};{1};{2};{3}\r\n", it.Rect.X, it.Rect.Y, it.Rect.Width, it.Rect.Height);
							sb.AppendFormat(ic, "angle={0}\r\n", it.Angle);
							sb.Append("flipx=").Append(it.FlipH ? "1" : "0").Append("\r\n").Append("flipy=").Append(it.FlipV ? "1" : "0").Append("\r\n");
							sb.Append("[gcode]\r\n");
							foreach (string l in it.Src) sb.Append(l).Append("\r\n");
							sb.Append("[end]\r\n");
						}
					File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(false));
				}
				catch (Exception ex) { MessageBox.Show("Could not save the workspace: " + ex.Message, "Workspace"); }
			}
		}

		private void OpenWs()
		{
			using (OpenFileDialog dlg = new OpenFileDialog())
			{
				dlg.Filter = "Laser workspace (*.lgws)|*.lgws"; dlg.InitialDirectory = WsDir(); dlg.RestoreDirectory = true;
				if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
				try
				{
					CultureInfo ic = CultureInfo.InvariantCulture;
					string[] lines = File.ReadAllLines(dlg.FileName);
					if (lines.Length == 0 || !lines[0].StartsWith("TTS5S-WORKSPACE")) { MessageBox.Show("That is not a workspace file.", "Workspace"); return; }
					string mat = ""; float aw = 0, ah = 0, ab = 10;
					List<Item> loaded = new List<Item>();
					bool v2 = lines[0].Contains("WORKSPACE 2");
					Item cur = null; bool inCode = false;
					RectangleF r1 = RectangleF.Empty; float ang1 = 0; List<string> g1 = new List<string>();   // version 1: one design
					for (int i = 1; i < lines.Length; i++)
					{
						string l = lines[i];
						if (inCode)
						{
							if (v2 && l == "[end]") { inCode = false; if (cur != null && cur.Src.Count > 0) loaded.Add(cur); cur = null; continue; }
							if (v2) { if (cur != null) cur.Src.Add(l); } else g1.Add(l);
							continue;
						}
						if (l == "[gcode]") { inCode = true; continue; }
						if (v2 && l == "[item]") { cur = new Item(); continue; }
						int eq = l.IndexOf('='); if (eq < 0) continue;
						string k = l.Substring(0, eq), v = l.Substring(eq + 1);
						string[] f = v.Split(';');
						if (k == "material") mat = v;
						else if (k == "grouped" && cur == null) grouped = v == "1";
						else if (k == "name" && cur != null) cur.Name = v;
						else if (k == "flipx" && cur != null) cur.FlipH = v == "1";
						else if (k == "flipy" && cur != null) cur.FlipV = v == "1";
						else if (k == "angle") { float aa; float.TryParse(v, NumberStyles.Float, ic, out aa); if (cur != null) cur.Angle = aa; else ang1 = aa; }
						else if (k == "area" && f.Length >= 3) { float.TryParse(f[0], NumberStyles.Float, ic, out aw); float.TryParse(f[1], NumberStyles.Float, ic, out ah); float.TryParse(f[2], NumberStyles.Float, ic, out ab); }
						else if (k == "rect" && f.Length >= 4) { float a, b, c, d; if (float.TryParse(f[0], NumberStyles.Float, ic, out a) && float.TryParse(f[1], NumberStyles.Float, ic, out b) && float.TryParse(f[2], NumberStyles.Float, ic, out c) && float.TryParse(f[3], NumberStyles.Float, ic, out d)) { RectangleF rr = new RectangleF(a, b, c, d); if (cur != null) cur.Rect = rr; else r1 = rr; } }
					}
					if (!v2 && g1.Count > 0) { Item one = new Item(); one.Src.AddRange(g1); one.Rect = r1; one.Angle = ang1; loaded.Add(one); }
					if (loaded.Count > 0 && !core.CanLoadNewFile) { MessageBox.Show("Wait until the current job or load has finished.", "Workspace"); return; }
					if (aw > 1 && ah > 1) WorkArea.SetSaved(aw, ah, ab);
					WorkMaterial.Load(mat);
					if (loaded.Count > 0)
					{
						Item first = loaded[0];
						string path = Path.Combine(Path.GetTempPath(), "workspace_job.nc");
						File.WriteAllText(path, string.Join("\r\n", first.Src.ToArray()) + "\r\n", new UTF8Encoding(false));
						havePending = first.Rect.Width > 0; pendRect = first.Rect; pendAngle = first.Angle; pendFlipH = first.FlipH; pendFlipV = first.FlipV; pendName = first.Name;
						pendExtra.Clear(); for (int i2 = 1; i2 < loaded.Count; i2++) pendExtra.Add(loaded[i2]);
						core.OpenFile(path);
					}
					if (!WorkArea.Calibrated)
						MessageBox.Show("Workspace opened. To bring the material outline and the plate back in place, move the head to the OUTER bottom-left corner and press \"Recall work area\".", "Workspace");
				}
				catch (Exception ex) { MessageBox.Show("Could not open the workspace: " + ex.Message, "Workspace"); }
			}
		}

		private void NoMaterial() { MessageBox.Show("Set the work material first (Rectangle or Outline).", "Work material"); }

		private void AddPointHere()
		{
			if (!WorkMaterial.Capturing) { MessageBox.Show("Press \"Outline (gamepad)\" first.", "Work material"); return; }
			GPoint m = core.MachinePosition; WorkMaterial.Add(new PointF(m.X, m.Y));
		}

		private void FinishOutline()
		{
			if (!WorkMaterial.Capturing) return;
			if (!WorkMaterial.Finish()) MessageBox.Show("An outline needs at least 3 points.", "Work material");
		}

		protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
		{
			if (Visible && WorkMaterial.Capturing && keyData == Keys.Enter) { AddPointHere(); return true; }
			if (Visible && canvas.Focused)
			{
				Keys kc = keyData & Keys.KeyCode;
				if (kc == Keys.Delete) { if (matSelected) { DeleteMaterial(); return true; } if (designSelected && hasDesign) { DeleteDesign(); return true; } }
				if (kc == Keys.Home) { ResetView(); return true; }
				if (kc == Keys.Left || kc == Keys.Right || kc == Keys.Up || kc == Keys.Down)
				{
					float st = (keyData & Keys.Shift) != 0 ? 10f : (keyData & Keys.Control) != 0 ? 0.1f : 1f;
					float dx = kc == Keys.Left ? -st : kc == Keys.Right ? st : 0, dy = kc == Keys.Down ? -st : kc == Keys.Up ? st : 0;
					if (matSelected) { WorkMaterial.Translate(dx, dy); WorkMaterial.Commit(); return true; }
					if (designSelected && hasDesign) { rect.X += dx; rect.Y += dy; Sync(true); return true; }
				}
			}
			return base.ProcessCmdKey(ref msg, keyData);
		}

		private void MaterialRect()
		{
			RectangleF p = PlateOnly();
			using (Form f = new Form())
			{
				f.Text = "Work material: rectangle"; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.StartPosition = FormStartPosition.CenterParent;
				f.MaximizeBox = f.MinimizeBox = false; f.ClientSize = new Size(300, 210); f.BackColor = Theme.Panel; f.ForeColor = Theme.Text;
				float w0 = Math.Min(100, p.Width), h0 = Math.Min(100, p.Height);
				NumericUpDown[] n = new NumericUpDown[4];
				string[] names = { "Width", "Height", "X (left)", "Y (bottom)" };
				float[] vals = { w0, h0, p.X + (p.Width - w0) / 2, p.Y + (p.Height - h0) / 2 };
				for (int i = 0; i < 4; i++)
				{
					Label l = new Label(); l.Text = names[i] + " (mm)"; l.Location = new Point(12, 14 + i * 32); l.Size = new Size(110, 20); f.Controls.Add(l);
					n[i] = new NumericUpDown(); n[i].DecimalPlaces = 1; n[i].Minimum = -3000; n[i].Maximum = 3000; n[i].Value = (decimal)Math.Round(vals[i], 1);
					n[i].Location = new Point(130, 11 + i * 32); n[i].Size = new Size(100, 22); f.Controls.Add(n[i]);
				}
				Button ok = new Button(); ok.Text = "Set material"; ok.DialogResult = DialogResult.OK; ok.Location = new Point(40, 160); ok.Size = new Size(110, 28); ok.FlatStyle = FlatStyle.System; f.Controls.Add(ok);
				Button cancel = new Button(); cancel.Text = "Cancel"; cancel.DialogResult = DialogResult.Cancel; cancel.Location = new Point(160, 160); cancel.Size = new Size(90, 28); cancel.FlatStyle = FlatStyle.System; f.Controls.Add(cancel);
				f.AcceptButton = ok; f.CancelButton = cancel;
				if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
				if (n[0].Value < 1 || n[1].Value < 1) return;
				WorkMaterial.SetRect(new RectangleF((float)n[2].Value, (float)n[3].Value, (float)n[0].Value, (float)n[1].Value), core.WorkingOffset);
			}
		}

		// ------------------------------------------------------------ design data

		// a picture or text was loaded while a design is already on the plate: keep the old designs and add this one next to them
		private void AddLoadedDesign()
		{
			Item cur = ReadFields(); slots[activeIdx] = cur; designBmp = null;
			List<string> lines = new List<string>();
			try { foreach (GrblCommand cmd in core.LoadedFile) lines.Add(cmd.Command ?? ""); } catch { }
			src.Clear(); strokes.Clear(); src.AddRange(lines); angle = 0; flipH = false; flipV = false;
			bool ok; try { ok = LoadDesign(src); } catch { ok = false; }
			if (!ok)
			{
				Item back = slots[activeIdx]; slots[activeIdx] = null; WriteFields(back);   // nothing usable: keep what we had
				return;
			}
			rect = orig; activeName = DesignTitle();
			BuildBitmap(src);
			float right = float.MinValue;
			foreach (Item o in slots) if (o != null) right = Math.Max(right, o.Rect.Right);
			RectangleF pl = PlateOnly();
			if (right > float.MinValue && right + 5 + rect.Width <= pl.Right) rect.X = right + 5;   // beside the others, not on top of them
			slots.Add(null); activeIdx = slots.Count - 1;
			if (cbFlipH != null) { cbFlipH.Checked = false; cbFlipV.Checked = false; }
			designSelected = true; matSelected = false;
			simDirty = true;
			Sync(false);
			applyDue = DateTime.UtcNow.AddMilliseconds(300);   // write all the designs into the job
		}

		private void ReloadIfNeeded()
		{
			if (!dirty) return;
			dirty = false;
			if (addNext && DateTime.UtcNow < addUntil && hasDesign && slots.Count > 0) { addNext = false; AddLoadedDesign(); return; }
			addNext = false;
			if (DateTime.UtcNow < selfLoadUntil || IsSelfFile()) return;   // that was our own placed file: keep every design with its placement, angle and source
			DisposeSlots();
			strokes.Clear();
			src.Clear();
			hasDesign = false;
			angle = 0; flipH = false; flipV = false;
			try { foreach (GrblCommand cmd in core.LoadedFile) src.Add(cmd.Command ?? ""); } catch { }
			try { hasDesign = LoadDesign(src); } catch { hasDesign = false; }
			if (!hasDesign) { src.Clear(); if (designBmp != null) { designBmp.Dispose(); designBmp = null; } }
			if (hasDesign)
			{
				rect = orig;
				activeName = DesignTitle();
				slots.Add(null); activeIdx = 0;
				BuildBitmap(src);
			}
			applyDue = DateTime.MaxValue;
			bool restored = false;
			if (hasDesign && havePending)
			{
				rect = pendRect; angle = pendAngle; flipH = pendFlipH; flipV = pendFlipV; restored = true;
				if (!string.IsNullOrEmpty(pendName)) activeName = pendName;
				foreach (Item x in pendExtra) AddSlot(x);
			}
			havePending = false; pendExtra.Clear();
			if (cbFlipH != null) { cbFlipH.Checked = flipH; cbFlipV.Checked = flipV; }
			Sync(false);
			if (restored) applyDue = DateTime.UtcNow.AddMilliseconds(700);   // put the stored placement into the job
		}

		// Redraws the design the way the laser would: separate horizontal lines every "spacing" mm, each as wide as the spot.
		// the design bitmap is a white mask (alpha = burn strength); this paints it in the ink colour of the current theme
		private static System.Drawing.Imaging.ImageAttributes InkAttrs(bool inv)
		{
			Color ink = Theme.Dark ? Color.FromArgb(238, 242, 250) : Color.FromArgb(28, 32, 40);
			float[][] m = {
				new float[] { 0, 0, 0, 0, 0 },
				new float[] { 0, 0, 0, 0, 0 },
				new float[] { 0, 0, 0, 0, 0 },
				new float[] { 0, 0, 0, inv ? -1f : 1f, 0 },
				new float[] { ink.R / 255f, ink.G / 255f, ink.B / 255f, inv ? 1f : 0f, 1 } };
			System.Drawing.Imaging.ImageAttributes a = new System.Drawing.Imaging.ImageAttributes();
			a.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix(m));
			return a;
		}

		private void BuildSim()
		{
			simDirty = false;
			if (simBmp != null) { simBmp.Dispose(); simBmp = null; }
			if (designBmp == null) return;
			try
			{
				float spacing = (float)nLine.Value, spot = (float)nSpot.Value;
				float k = Math.Max(0.5f, Math.Min(20f, 3000f / Math.Max(orig.Width, orig.Height)));
				int bw = (int)Math.Ceiling(orig.Width * k) + 2, bh = (int)Math.Ceiling(orig.Height * k) + 2;
				int sw = designBmp.Width, sh = designBmp.Height;
				int[] sp = new int[sw * sh], dp = new int[bw * bh];
				System.Drawing.Imaging.BitmapData sd = designBmp.LockBits(new Rectangle(0, 0, sw, sh), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
				System.Runtime.InteropServices.Marshal.Copy(sd.Scan0, sp, 0, sp.Length);
				designBmp.UnlockBits(sd);
				float y0 = orig.Y, top = orig.Y + orig.Height;
				for (int j = 0; j < bh; j++)
				{
					float yw = top - (j - 1) / k;                          // world y of this row
					double n = Math.Round((yw - y0) / spacing);
					float yc = y0 + (float)n * spacing;                    // center of the nearest scan line
					if (Math.Abs(yw - yc) > spot / 2 || yc < y0 - spot / 2 || yc > top + spot / 2) continue;
					int sr = (int)Math.Round((top - yc) * srcK + 1);
					sr = Math.Max(0, Math.Min(sh - 1, sr));
					for (int i = 0; i < bw; i++)
					{
						int sc = (int)Math.Round((i - 1) / k * srcK + 1);
						sc = Math.Max(0, Math.Min(sw - 1, sc));
						dp[j * bw + i] = sp[sr * sw + sc];
					}
				}
				Bitmap bmp = new Bitmap(bw, bh, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
				System.Drawing.Imaging.BitmapData dd = bmp.LockBits(new Rectangle(0, 0, bw, bh), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
				System.Runtime.InteropServices.Marshal.Copy(dp, 0, dd.Scan0, dp.Length);
				bmp.UnlockBits(dd);
				simBmp = bmp;
			}
			catch { if (simBmp != null) { simBmp.Dispose(); simBmp = null; } }
		}

		private void UpdateSimLabel()
		{
			if (lblSim == null) return;
			string t = (detSpacing > 0 ? string.Format(CultureInfo.InvariantCulture, "This job: lines about {0:0.###} mm apart.\r\n", detSpacing) : "This job: no regular scan lines found (vector job).\r\n")
				+ "Lines closer than the spot size overlap into solid fill; wider apart they leave gaps. The real spacing is set in the image import dialog (Quality / line interval), not here.";
			if (lblSim.Text != t) lblSim.Text = t;
		}

		private void BuildBitmap(List<string> lines)
		{
			if (designBmp != null) { designBmp.Dispose(); designBmp = null; }
			try
			{
				float k = Math.Max(0.5f, Math.Min(8f, 1800f / Math.Max(orig.Width, orig.Height)));
				srcK = k; simDirty = true; detSpacing = 0; noInk = true; int drawn = 0;
				HashSet<int> rowsY = new HashSet<int>();
				int bw = (int)Math.Ceiling(orig.Width * k) + 2, bh = (int)Math.Ceiling(orig.Height * k) + 2;
				Bitmap bmp = new Bitmap(bw, bh, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
				Pen[] pens = new Pen[32];
				for (int i = 0; i < pens.Length; i++)
				{
					// theme-neutral mask: white with the burn strength as alpha; it is recoloured when drawn (see InkAttrs)
					int alpha = 120 + (135 * i) / (pens.Length - 1);
					pens[i] = new Pen(Color.FromArgb(alpha, 255, 255, 255), 1.2f);
				}
				using (Graphics g = Graphics.FromImage(bmp))
				{
					g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
					bool rel = false; float x = 0, y0 = 0, sv = -1; int motion = 0; bool lon = true;
					float top = orig.Y + orig.Height;
					foreach (string line in lines)
					{
						float px = x, py = y0;
						string tx = line ?? ""; int cc = tx.IndexOfAny(new[] { ';', '(' }); if (cc >= 0) tx = tx.Substring(0, cc);
						ParseLaser(tx, ref sv, ref lon);
						if (!WorkArea.ParseMove(line, ref rel, ref x, ref y0, ref motion)) continue;
						if (motion < 1 || motion > 3 || !lon || sv == 0) continue;
						float lvl = sv < 0 ? 1f : Math.Min(1f, sv / maxS);
						int pi = Math.Max(0, Math.Min(pens.Length - 1, (int)(lvl * (pens.Length - 1))));
						if (Math.Abs(y0 - py) < 0.0005f && Math.Abs(x - px) > 0.0005f && rowsY.Count < 20000) rowsY.Add((int)Math.Round(y0 * 1000));
						g.DrawLine(pens[pi], (px - orig.X) * k + 1, (top - py) * k + 1, (x - orig.X) * k + 1, (top - y0) * k + 1); drawn++;
					}
				}
				foreach (Pen pn in pens) pn.Dispose();
				noInk = drawn == 0;
				designBmp = bmp;
				if (rowsY.Count >= 5)
				{
					List<int> ys = new List<int>(rowsY); ys.Sort();
					List<int> df = new List<int>();
					for (int i = 1; i < ys.Count; i++) df.Add(ys[i] - ys[i - 1]);
					df.Sort();
					detSpacing = df[df.Count / 2] / 1000f;
					if (!quiet && detSpacing >= 0.02f && detSpacing <= 2f) nLine.Value = (decimal)Math.Round(detSpacing, 2);
				}
			}
			catch { if (designBmp != null) { designBmp.Dispose(); designBmp = null; } noInk = true; }
		}

		private bool LoadDesign(List<string> lines)
		{
			if (lines == null || lines.Count == 0) return false;
			float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
			bool rel = false; float x = 0, y0 = 0; int motion = 0;
			maxS = 1;
			float sv = -1; bool lon = true;   // modal S and laser on/off: blank (S0) background is not part of the design
			List<PointF> cur = null;
			int n = lines.Count, stride = Math.Max(1, n / 20000), i = 0;
			foreach (string line in lines)
			{
				i++;
				float px = x, py = y0;
				string tx = line ?? ""; int cc = tx.IndexOfAny(new[] { ';', '(' }); if (cc >= 0) tx = tx.Substring(0, cc);
				ParseLaser(tx, ref sv, ref lon);
				if (!WorkArea.ParseMove(line, ref rel, ref x, ref y0, ref motion)) continue;
				if (motion >= 1 && motion <= 3 && lon && sv != 0)
				{
					if (sv > maxS) maxS = sv;
					if (cur == null) { cur = new List<PointF>(); cur.Add(new PointF(px, py)); }
					if (i % stride == 0 || cur.Count < 2) cur.Add(new PointF(x, y0));
					minX = Math.Min(minX, Math.Min(x, px)); maxX = Math.Max(maxX, Math.Max(x, px));
					minY = Math.Min(minY, Math.Min(y0, py)); maxY = Math.Max(maxY, Math.Max(y0, py));
				}
				else if (cur != null) { if (cur.Count > 1) strokes.Add(cur.ToArray()); cur = null; }
			}
			if (cur != null && cur.Count > 1) strokes.Add(cur.ToArray());
			if (minX > maxX) return false;
			orig = new RectangleF(minX, minY, Math.Max(maxX - minX, 0.1f), Math.Max(maxY - minY, 0.1f));
			return true;
		}

		private RectangleF PlateOnly()
		{
			if (WorkArea.Calibrated) return WorkArea.LimitInWork(core.WorkingOffset);
			float w = 300, h = 300;
			try { w = (float)GrblCore.Configuration.TableWidth; h = (float)GrblCore.Configuration.TableHeight; } catch { }
			return new RectangleF(0, 0, w, h);
		}

		// ------------------------------------------------------------ sync / actions

		private void Sync(bool jog)
		{
			lblEmpty.Visible = !hasDesign;
			if (!WorkMaterial.Has) matSelected = false;
			if (!hasDesign) designSelected = false;
			updating = true;
			if (hasDesign)
			{
				if (cbFlipH != null && (cbFlipH.Checked != flipH || cbFlipV.Checked != flipV)) { cbFlipH.Checked = flipH; cbFlipV.Checked = flipV; }
				PointF c = Ctr;
				nX.Value = Clamp(c.X); nY.Value = Clamp(c.Y); nW.Value = Clamp(rect.Width); nH.Value = Clamp(rect.Height);
				angle = NormAngle(angle);
				nA.Value = Clamp(angle); tbA.Value = (int)Math.Max(-180, Math.Min(180, Math.Round(angle)));
			}
			updating = false;

			RectangleF p = PlateOnly();
			RectangleF rb = hasDesign ? RotBox() : RectangleF.Empty;
			bool outPlate = hasDesign && (rb.Left < p.Left - 0.05f || rb.Right > p.Right + 0.05f || rb.Top < p.Top - 0.05f || rb.Bottom > p.Bottom + 0.05f);
			outsideMaterial = false;
			if (hasDesign && WorkMaterial.Has)
			{
				GPoint w = core.WorkingOffset;
				foreach (PointF t in Corners()) if (!WorkMaterial.Contains(t, w)) { outsideMaterial = true; break; }
				if (!outsideMaterial)
				{
					int step = Math.Max(1, TotalPts() / 300), k = 0;
					foreach (PointF[] st in strokes) foreach (PointF q in st) { if (k++ % step != 0) continue; if (!WorkMaterial.Contains(Map(q), w)) { outsideMaterial = true; break; } }
				}
			}
			StringBuilder sb = new StringBuilder();
			sb.AppendFormat(CultureInfo.InvariantCulture, "Plate: {0:0.#} x {1:0.#} mm ({2})", p.Width, p.Height, WorkArea.Calibrated ? "usable area" : "table size, not calibrated");
			if (hasDesign) sb.AppendFormat(CultureInfo.InvariantCulture, "\r\nDesign: {0:0.#} x {1:0.#} mm  ({2:0}% x {3:0}%), rotated {4:0.#} deg", rect.Width, rect.Height, 100 * rect.Width / orig.Width, 100 * rect.Height / orig.Height, angle);
			if (outPlate) sb.Append("\r\nDESIGN IS OUTSIDE THE PLATE");
			if (outsideMaterial) sb.Append("\r\nDESIGN GOES PAST THE MATERIAL");
			lblInfo.Text = sb.ToString();
			lblInfo.ForeColor = (outPlate || outsideMaterial) ? Color.Firebrick : Theme.Dim;
			canvas.Invalidate();
			if (jog) { LiveJog(false); QueueApply(); }
		}

		private int TotalPts() { int t = 0; foreach (PointF[] s in strokes) t += s.Length; return t; }
		private static decimal Clamp(float v) { return (decimal)Math.Max(-3000, Math.Min(3000, Math.Round(v, 1))); }

		private void CenterOnPlate()
		{
			if (!hasDesign) return;
			RectangleF p = PlateOnly();
			rect.X = p.X + (p.Width - rect.Width) / 2; rect.Y = p.Y + (p.Height - rect.Height) / 2; Sync(true);
		}

		private void CenterOnMaterial()
		{
			if (!hasDesign) return;
			if (!WorkMaterial.Has) { NoMaterial(); return; }
			RectangleF b = WorkMaterial.BoundsWork(core.WorkingOffset);
			rect.X = b.X + (b.Width - rect.Width) / 2; rect.Y = b.Y + (b.Height - rect.Height) / 2; Sync(true);
		}

		private void FitTo(RectangleF b)
		{
			if (!hasDesign) return;
			RectangleF rb = RotBox();
			float sc = Math.Min(b.Width / Math.Max(rb.Width, 0.01f), b.Height / Math.Max(rb.Height, 0.01f));
			PointF c = new PointF(b.X + b.Width / 2, b.Y + b.Height / 2);
			rect.Width *= sc; rect.Height *= sc;
			rect.X = c.X - rect.Width / 2; rect.Y = c.Y - rect.Height / 2;
			Sync(true);
		}

		private void HomeHead()
		{
			if (!core.JogEnabled) return;
			core.SendImmediate(0x85, true);
			core.EnqueueCommand(new GrblCommand("$J=G90 G21 X0 Y0 F3000"));
		}

		private void CanvasDouble(object s, MouseEventArgs e)
		{
			if (Hit(e.Location) != Drag.None || !WorkArea.Calibrated || !core.JogEnabled) return;
			PointF w = ToWork(e.Location);
			RectangleF lim = WorkArea.LimitInWork(core.WorkingOffset);
			float cx = Math.Max(lim.Left, Math.Min(lim.Right, w.X)), cy = Math.Max(lim.Top, Math.Min(lim.Bottom, w.Y));
			core.SendImmediate(0x85, true);
			core.EnqueueCommand(new GrblCommand("$J=G90 G21 X" + cx.ToString("0.###", CultureInfo.InvariantCulture) + " Y" + cy.ToString("0.###", CultureInfo.InvariantCulture) + " F3000"));
		}

		// live view: move the head (laser OFF, jog only) to the middle of the design, never outside the usable area
		private void LiveJog(bool force)
		{
			if (!cbLive.Checked || !hasDesign || !WorkArea.Calibrated || !core.JogEnabled) return;
			if (!force && (DateTime.UtcNow - lastJog).TotalMilliseconds < 150) return;
			lastJog = DateTime.UtcNow;
			RectangleF lim = WorkArea.LimitInWork(core.WorkingOffset);
			float cx = Math.Max(lim.Left, Math.Min(lim.Right, rect.X + rect.Width / 2));
			float cy = Math.Max(lim.Top, Math.Min(lim.Bottom, rect.Y + rect.Height / 2));
			core.SendImmediate(0x85, true);   // cancel the previous jog
			core.EnqueueCommand(new GrblCommand("$J=G90 G21 X" + cx.ToString("0.###", CultureInfo.InvariantCulture) + " Y" + cy.ToString("0.###", CultureInfo.InvariantCulture) + " F3000"));
		}

		// ------------------------------------------------------------ canvas

		private float baseScale, baseOffX, baseOffY;

		// base view = the plate fitted to the window; zoom / pan sit on top of it
		private void ComputeBase()
		{
			RectangleF v = PlateOnly();
			if (WorkArea.Calibrated) v = RectangleF.Union(v, RectangleF.Inflate(WorkArea.OuterInWork(core.WorkingOffset), 4, 4));
			float m = 34;
			baseScale = Math.Max(0.01f, Math.Min((canvas.Width - 2 * m) / v.Width, (canvas.Height - 2 * m) / v.Height));
			baseOffX = (canvas.Width - v.Width * baseScale) / 2 - v.X * baseScale;
			baseOffY = (canvas.Height + v.Height * baseScale) / 2 + v.Y * baseScale;
		}

		private void ComputeLayout()
		{
			ComputeBase();
			scale = baseScale * zoom;
			offX = baseOffX * zoom + panX;
			offY = baseOffY * zoom + panY;
		}

		private void CanvasWheel(object sender, MouseEventArgs e)
		{
			float nz = Math.Max(0.3f, Math.Min(80f, zoom * (e.Delta > 0 ? 1.2f : 1f / 1.2f)));
			float f = nz / zoom;
			panX = e.X - f * (e.X - panX); panY = e.Y - f * (e.Y - panY);
			zoom = nz;
			canvas.Invalidate();
		}

		private void ResetView() { zoom = 1f; panX = 0; panY = 0; canvas.Invalidate(); }

		private PointF ToScr(float wx, float wy) { return new PointF(offX + wx * scale, offY - wy * scale); }
		private PointF ToWork(Point p) { return new PointF((p.X - offX) / scale, (offY - p.Y) / scale); }
		private PointF Map(PointF p) { return WorldRot(rect.X + (p.X - orig.X) * rect.Width / orig.Width, rect.Y + (p.Y - orig.Y) * rect.Height / orig.Height); }

		private PointF[] Handles()
		{
			float l = rect.Left, r = rect.Right, b = rect.Top, t = rect.Bottom, mx = rect.X + rect.Width / 2, my = rect.Y + rect.Height / 2;
			PointF[] w = { WorldRot(l, t), WorldRot(mx, t), WorldRot(r, t), WorldRot(r, my), WorldRot(r, b), WorldRot(mx, b), WorldRot(l, b), WorldRot(l, my) };
			PointF[] sc = new PointF[8];
			for (int i = 0; i < 8; i++) sc[i] = ToScr(w[i].X, w[i].Y);
			return sc;
		}

		private PointF RotateHandle()
		{
			PointF n = Handles()[1];
			PointF up = Rot(new PointF(0, 1), angle);
			return new PointF(n.X + up.X * 28, n.Y - up.Y * 28);
		}

		// gamepad status (green connected / red not found) and a picture of what each button does
		private void DrawPadHud(Graphics g)
		{
			bool on = LaserExtras.PadConnected;
			Color sc = on ? Color.FromArgb(60, 205, 105) : Color.FromArgb(240, 90, 90);
			float y1 = canvas.Height - 84, y2 = canvas.Height - 60;
			System.Drawing.Drawing2D.SmoothingMode old = g.SmoothingMode;
			g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
			using (Brush sb = new SolidBrush(sc))
			using (Font bf = new Font(Font, FontStyle.Bold))
			{
				g.FillEllipse(sb, 8, y1 + 3, 12, 12);
				g.DrawString(LaserExtras.PadShort, bf, sb, 26, y1);
			}
			float x = 8;
			PadBadge(g, ref x, y2, "A", Color.FromArgb(72, 190, 90), "zero / next corner", on);
			PadBadge(g, ref x, y2, "B", Color.FromArgb(226, 76, 76), "go to zero", on);
			PadBadge(g, ref x, y2, "X", Color.FromArgb(70, 130, 225), "focus", on);
			PadBadge(g, ref x, y2, "Y", Color.FromArgb(232, 192, 40), "set origin", on);
			PadKey(g, ref x, y2, "LB", null, on); PadKey(g, ref x, y2, "RB", "speed", on);
			PadKey(g, ref x, y2, "LT", "precise", on);
			PadKey(g, ref x, y2, "RT", "turbo", on);
			g.SmoothingMode = old;
		}

		private void PadBadge(Graphics g, ref float x, float y, string letter, Color col, string label, bool on)
		{
			using (Brush b = new SolidBrush(Color.FromArgb(on ? 255 : 120, col)))
				g.FillEllipse(b, x, y, 19, 19);
			using (Font bf = new Font(Font, FontStyle.Bold))
			{
				SizeF ls = g.MeasureString(letter, bf);
				g.DrawString(letter, bf, Brushes.White, x + (19 - ls.Width) / 2f + 1, y + (19 - ls.Height) / 2f + 1);
			}
			x += 24;
			g.DrawString(label, Font, textBrush, x, y + 2);
			x += g.MeasureString(label, Font).Width + 12;
		}

		private void PadKey(Graphics g, ref float x, float y, string key, string label, bool on)
		{
			using (Font bf = new Font(Font, FontStyle.Bold))
			{
				float w = g.MeasureString(key, bf).Width + 6;
				RectangleF r = new RectangleF(x, y, w, 19);
				using (Brush b = new SolidBrush(Color.FromArgb(on ? 255 : 150, Theme.Card))) g.FillRectangle(b, r);
				using (Pen pn = new Pen(Theme.Border)) g.DrawRectangle(pn, r.X, r.Y, r.Width, r.Height);
				g.DrawString(key, bf, textBrush, x + 3, y + 2);
				x += w + 4;
			}
			if (label != null)
			{
				g.DrawString(label, Font, textBrush, x, y + 2);
				x += g.MeasureString(label, Font).Width + 12;
			}
		}

		private void DrawBmp(Graphics g, Bitmap bmp, RectangleF rc, float ang, bool fh, bool fv)
		{
			PointF cs0 = ToScr(rc.X + rc.Width / 2, rc.Y + rc.Height / 2);
			float dw = rc.Width * scale, dh = rc.Height * scale;
			System.Drawing.Drawing2D.GraphicsState gs = g.Save();
			g.TranslateTransform(cs0.X, cs0.Y);
			g.RotateTransform(-ang);
			g.ScaleTransform(fh ? -1f : 1f, fv ? -1f : 1f);   // mirror inside the design's own frame
			g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
			g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
			using (System.Drawing.Imaging.ImageAttributes ink = InkAttrs(false))
				g.DrawImage(bmp, new PointF[] { new PointF(-dw / 2, -dh / 2), new PointF(dw / 2, -dh / 2), new PointF(-dw / 2, dh / 2) },
					new RectangleF(1, 1, bmp.Width - 2, bmp.Height - 2), GraphicsUnit.Pixel, ink);
			g.Restore(gs);
		}

		private void PaintCanvas(object s, PaintEventArgs e)
		{
			Graphics g = e.Graphics;
			g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
			ComputeLayout();
			GPoint wco = core.WorkingOffset;
			RectangleF p = PlateOnly();
			PointF tl = ToScr(p.Left, p.Bottom), br = ToScr(p.Right, p.Top);
			RectangleF pr = new RectangleF(tl.X, tl.Y, br.X - tl.X, br.Y - tl.Y);

			if (WorkArea.Calibrated)
			{
				RectangleF o = WorkArea.OuterInWork(wco);
				PointF a = ToScr(o.Left, o.Bottom), b = ToScr(o.Right, o.Top);
				using (Pen red = new Pen(Color.FromArgb(200, Color.IndianRed), 1.5f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash }) g.DrawRectangle(red, a.X, a.Y, b.X - a.X, b.Y - a.Y);
			}
			using (Brush bg = new SolidBrush(Theme.Plate)) g.FillRectangle(bg, pr);
			using (Pen minor = new Pen(Theme.GridMinor)) using (Pen major = new Pen(Theme.GridMajor))
			{
				for (float gx = (float)Math.Ceiling(p.Left / 10) * 10; gx <= p.Right + 0.01f; gx += 10)
				{ PointF a = ToScr(gx, p.Bottom), b = ToScr(gx, p.Top); g.DrawLine(Math.Abs(gx % 50) < 0.01f ? major : minor, a, b); }
				for (float gy = (float)Math.Ceiling(p.Top / 10) * 10; gy <= p.Bottom + 0.01f; gy += 10)
				{ PointF a = ToScr(p.Left, gy), b = ToScr(p.Right, gy); g.DrawLine(Math.Abs(gy % 50) < 0.01f ? major : minor, a, b); }
			}
			using (Brush tb = new SolidBrush(Theme.Dim))
			{
				for (float gx = (float)Math.Ceiling(p.Left / 50) * 50; gx <= p.Right + 0.01f; gx += 50) { PointF a = ToScr(gx, p.Top); g.DrawString(((int)gx).ToString(), Font, tb, a.X - 8, a.Y + 3); }
				for (float gy = (float)Math.Ceiling(p.Top / 50) * 50; gy <= p.Bottom + 0.01f; gy += 50) { PointF a = ToScr(p.Left, gy); g.DrawString(((int)gy).ToString(), Font, tb, a.X - 28, a.Y - 7); }
			}
			using (Pen outline = new Pen(WorkArea.Calibrated ? Color.SeaGreen : Color.SteelBlue, 2)) g.DrawRectangle(outline, pr.X, pr.Y, pr.Width, pr.Height);

			PointF org = ToScr(0, 0);
			using (Pen op = new Pen(Color.Orange, 2)) { g.DrawLine(op, org.X - 8, org.Y, org.X + 8, org.Y); g.DrawLine(op, org.X, org.Y - 8, org.X, org.Y + 8); }
			g.DrawString("origin", Font, Brushes.Orange, org.X + 8, org.Y + 2);

			// work material
			PointF[] mw = WorkMaterial.WorkPoints(wco);
			if (mw.Length >= 2)
			{
				PointF[] ms = new PointF[mw.Length];
				for (int i = 0; i < mw.Length; i++) ms[i] = ToScr(mw[i].X, mw[i].Y);
				if (WorkMaterial.Closed && ms.Length >= 3)
					using (Brush wood = new SolidBrush(Color.FromArgb(90, 176, 124, 70))) g.FillPolygon(wood, ms);
				using (Pen mp = new Pen(matSelected ? Color.Yellow : Color.FromArgb(230, 220, 150, 60), matSelected ? 4 : 2))
				{
					if (WorkMaterial.Closed) g.DrawPolygon(mp, ms); else g.DrawLines(mp, ms);
				}
			}
			if (mw.Length > 0)
				for (int i = 0; i < mw.Length; i++) { PointF q = ToScr(mw[i].X, mw[i].Y); g.FillEllipse(Brushes.Gold, q.X - 4, q.Y - 4, 8, 8); }
			if (matSelected && WorkMaterial.Has && !WorkMaterial.Capturing)
				foreach (PointF hq in MatHandlePts()) { g.FillRectangle(Brushes.White, hq.X - 5, hq.Y - 5, 10, 10); g.DrawRectangle(Pens.Goldenrod, hq.X - 5, hq.Y - 5, 10, 10); }

			// design
			if (hasDesign)
			{
				RectangleF rbx = RotBox();
				bool bad = outsideMaterial || rbx.Left < p.Left - 0.05f || rbx.Right > p.Right + 0.05f || rbx.Top < p.Top - 0.05f || rbx.Bottom > p.Bottom + 0.05f;
				for (int si = 0; si < slots.Count; si++)
				{
					Item o = slots[si]; if (o == null) continue;   // the other designs on the plate
					if (o.Bmp != null) DrawBmp(g, o.Bmp, o.Rect, o.Angle, o.FlipH, o.FlipV);
					PointF[] oc = ItemCorners(o); PointF[] os = new PointF[4];
					for (int q = 0; q < 4; q++) os[q] = ToScr(oc[q].X, oc[q].Y);
					using (Pen op2 = new Pen(Theme.Dim) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }) g.DrawPolygon(op2, os);
				}
				Bitmap shown = designBmp;
				if (cbSim.Checked && designBmp != null) { if (simDirty || simBmp == null) BuildSim(); if (simBmp != null) shown = simBmp; }
				if (shown != null) DrawBmp(g, shown, rect, angle, flipH, flipV);
				if (grouped)
				{
					float gx0 = float.MaxValue, gy0 = float.MaxValue, gx1 = float.MinValue, gy1 = float.MinValue;
					List<PointF> gp = new List<PointF>();
					RectangleF ab = RotBox(); gp.Add(new PointF(ab.Left, ab.Top)); gp.Add(new PointF(ab.Right, ab.Bottom));
					foreach (Item o in slots) if (o != null) gp.AddRange(ItemCorners(o));
					if (WorkMaterial.Has) { RectangleF mb = WorkMaterial.BoundsWork(core.WorkingOffset); gp.Add(new PointF(mb.Left, mb.Top)); gp.Add(new PointF(mb.Right, mb.Bottom)); }
					foreach (PointF q in gp) { gx0 = Math.Min(gx0, q.X); gy0 = Math.Min(gy0, q.Y); gx1 = Math.Max(gx1, q.X); gy1 = Math.Max(gy1, q.Y); }
					PointF ga = ToScr(gx0, gy1), gb = ToScr(gx1, gy0);
					using (Pen gpn = new Pen(Theme.Accent, 2f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
						g.DrawRectangle(gpn, ga.X - 6, ga.Y - 6, gb.X - ga.X + 12, gb.Y - ga.Y + 12);
					using (Brush gbr = new SolidBrush(Theme.Accent)) g.DrawString("GROUP: moves together", Font, gbr, ga.X - 6, ga.Y - 24);
				}
				if (shown == null || noInk)
				{
					PointF cm = ToScr(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
					using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
						g.DrawString("No picture to show here.\nThe job has no laser-on moves,\nor the preview could not be drawn.", Font, textBrush, cm.X, cm.Y, sf);
				}
				PointF[] cw = Corners();
				PointF[] cs2 = new PointF[4];
				for (int i = 0; i < 4; i++) cs2[i] = ToScr(cw[i].X, cw[i].Y);
				if (bad) using (Brush warn = new SolidBrush(Color.FromArgb(45, Color.OrangeRed))) g.FillPolygon(warn, cs2);
				using (Pen bb = new Pen(bad ? Color.OrangeRed : designSelected ? Theme.Text : Theme.Dim) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
					g.DrawPolygon(bb, cs2);
				PointF nh = Handles()[1], rh = RotateHandle();
				g.DrawLine(Pens.Gray, nh, rh);
				g.FillEllipse(Brushes.LimeGreen, rh.X - 6, rh.Y - 6, 12, 12); g.DrawEllipse(Pens.Black, rh.X - 6, rh.Y - 6, 12, 12);
				foreach (PointF h in Handles()) { g.FillRectangle(Brushes.White, h.X - 4, h.Y - 4, 8, 8); g.DrawRectangle(Pens.Black, h.X - 4, h.Y - 4, 8, 8); }
				PointF c = ToScr(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
				using (Pen cp = new Pen(Color.Lime, 1.5f)) { g.DrawEllipse(cp, c.X - 6, c.Y - 6, 12, 12); g.DrawLine(cp, c.X - 9, c.Y, c.X + 9, c.Y); g.DrawLine(cp, c.X, c.Y - 9, c.X, c.Y + 9); }
				g.DrawString(string.Format(CultureInfo.InvariantCulture, "{0:0.#} x {1:0.#} mm  {2:0.#} deg", rect.Width, rect.Height, angle), Font, textBrush, cs2[0].X, Math.Max(2, cs2[0].Y - 32));
			}

			// laser head
			GPoint wp = core.WorkPosition;
			PointF hp = ToScr(wp.X, wp.Y);
			using (Pen hpn = new Pen(Color.Red, 2)) { g.DrawLine(hpn, hp.X - 8, hp.Y, hp.X + 8, hp.Y); g.DrawLine(hpn, hp.X, hp.Y - 8, hp.X, hp.Y + 8); }

			// readout
			GPoint hmp = core.MachinePosition;
			string hud = string.Format(CultureInfo.InvariantCulture, "Head  X {0:0.0}  Y {1:0.0}  (work)    machine X {2:0.0}  Y {3:0.0}    {4}", wp.X, wp.Y, hmp.X, hmp.Y, core.MachineStatus);
			DrawPadHud(g);
			g.DrawString(hud, Font, hudBrush, 8, canvas.Height - 38);
			g.DrawString(WorkArea.Calibrated ? "Scroll = zoom, middle-drag = pan, Home = reset view. Double-click an empty spot to move the head there (laser off). Click an item then Delete / arrows." : "Calibrate the work area to enable click-to-move.", Font, hudBrush, 8, canvas.Height - 20);
		}

		// the eight resize handles of the selected work material (screen points: NW N NE E SE S SW W)
		private PointF[] MatHandlePts()
		{
			RectangleF b = WorkMaterial.BoundsWork(core.WorkingOffset);
			float l = b.Left, r = b.Right, lo = b.Top, hi = b.Bottom, mx = (l + r) / 2f, my = (lo + hi) / 2f;
			return new[] { ToScr(l, hi), ToScr(mx, hi), ToScr(r, hi), ToScr(r, my), ToScr(r, lo), ToScr(mx, lo), ToScr(l, lo), ToScr(l, my) };
		}
		private int MatHandleAt(Point m)
		{
			if (!matSelected || !WorkMaterial.Has) return -1;
			PointF[] hs = MatHandlePts();
			for (int i = 0; i < hs.Length; i++) if (Math.Abs(m.X - hs[i].X) <= 8 && Math.Abs(m.Y - hs[i].Y) <= 8) return i;
			return -1;
		}

		private Drag Hit(Point m)
		{
			if (!hasDesign) return Drag.None;
			PointF rh = RotateHandle();
			if (Math.Abs(m.X - rh.X) <= 9 && Math.Abs(m.Y - rh.Y) <= 9) return Drag.Rotate;
			PointF[] hs = Handles();
			Drag[] ids = { Drag.NW, Drag.N, Drag.NE, Drag.E, Drag.SE, Drag.S, Drag.SW, Drag.W };
			for (int i = 0; i < hs.Length; i++) if (Math.Abs(m.X - hs[i].X) <= 7 && Math.Abs(m.Y - hs[i].Y) <= 7) return ids[i];
			PointF w = ToWork(m), c = Ctr;
			PointF lw = Rot(new PointF(w.X - c.X, w.Y - c.Y), -angle);
			lw = new PointF(lw.X + c.X, lw.Y + c.Y);
			if (lw.X >= rect.Left && lw.X <= rect.Right && lw.Y >= rect.Top && lw.Y <= rect.Bottom) return Drag.Move;
			return Drag.None;
		}

		// shift every design (the selected one and the others) by the same amount
		private void MoveDesigns(float dx, float dy)
		{
			rect.X += dx; rect.Y += dy;
			foreach (Item o in slots) if (o != null) o.Rect = new RectangleF(o.Rect.X + dx, o.Rect.Y + dy, o.Rect.Width, o.Rect.Height);
			Sync(false);
		}

		private void CanvasDown(object s, MouseEventArgs e)
		{
			canvas.Focus();
			if (e.Button == MouseButtons.Middle) { panning = true; panFrom = e.Location; pan0 = new PointF(panX, panY); canvas.Cursor = Cursors.Hand; return; }
			if (e.Button != MouseButtons.Left) { drag = Drag.None; return; }
			int mhi = MatHandleAt(e.Location);
			if (mhi >= 0) { drag = Drag.ResizeMat; matHandle = mhi; matBounds0 = WorkMaterial.BoundsWork(core.WorkingOffset); dragStartWork = ToWork(e.Location); return; }
			drag = Hit(e.Location);
			if (drag == Drag.None && hasDesign) { int oi = HitOther(ToWork(e.Location)); if (oi >= 0) { SelectSlot(oi); drag = Hit(e.Location); } }
			dragStartWork = ToWork(e.Location); dragStartRect = rect;
			bool wasM = matSelected, wasD = designSelected;
			designSelected = drag != Drag.None;
			matSelected = drag == Drag.None && WorkMaterial.Has && WorkMaterial.Contains(dragStartWork, core.WorkingOffset);   // click the material to select it: drag moves it, Delete removes it
			if (matSelected) { drag = Drag.MoveMat; matLast = dragStartWork; }
			if (wasM != matSelected || wasD != designSelected) { canvas.Invalidate(); UpdateMatLabel(); }
		}

		private void CanvasUp(object s, MouseEventArgs e) { if (panning) { panning = false; canvas.Cursor = Cursors.Default; return; } if (drag == Drag.MoveMat || drag == Drag.ResizeMat) { WorkMaterial.Commit(); drag = Drag.None; if (grouped && hasDesign) { LiveJog(true); QueueApply(); } return; } if (e.Button == MouseButtons.Right) { ShowContext(e.Location); return; } if (drag != Drag.None) { LiveJog(true); drag = Drag.None; QueueApply(); } drag = Drag.None; }

		private void CanvasMove(object s, MouseEventArgs e)
		{
if (panning) { panX = pan0.X + (e.X - panFrom.X); panY = pan0.Y + (e.Y - panFrom.Y); canvas.Invalidate(); return; }
			if (drag == Drag.None)
			{
				int mh0 = MatHandleAt(e.Location);
				if (mh0 >= 0) { canvas.Cursor = (mh0 == 1 || mh0 == 5) ? Cursors.SizeNS : (mh0 == 3 || mh0 == 7) ? Cursors.SizeWE : (mh0 == 0 || mh0 == 4) ? Cursors.SizeNWSE : Cursors.SizeNESW; return; }
				Drag h = Hit(e.Location);
				canvas.Cursor = (h == Drag.None && WorkMaterial.Has && WorkMaterial.Contains(ToWork(e.Location), core.WorkingOffset)) ? Cursors.SizeAll : h == Drag.Rotate ? Cursors.Hand : h == Drag.Move ? Cursors.SizeAll : h == Drag.None ? Cursors.Default :
					(h == Drag.N || h == Drag.S) ? Cursors.SizeNS : (h == Drag.E || h == Drag.W) ? Cursors.SizeWE :
					(h == Drag.NW || h == Drag.SE) ? Cursors.SizeNWSE : Cursors.SizeNESW;
				return;
			}
			if (e.Button != MouseButtons.Left) { drag = Drag.None; return; }
PointF w = ToWork(e.Location);
			if (drag == Drag.ResizeMat)
			{
				float ml = matBounds0.Left, mr = matBounds0.Right, mlo = matBounds0.Top, mhi = matBounds0.Bottom;
				bool west = matHandle == 0 || matHandle == 6 || matHandle == 7, east = matHandle == 2 || matHandle == 3 || matHandle == 4;
				bool north = matHandle == 0 || matHandle == 1 || matHandle == 2, south = matHandle == 4 || matHandle == 5 || matHandle == 6;
				if (west) ml = Math.Min(w.X, mr - 5);
				if (east) mr = Math.Max(w.X, ml + 5);
				if (south) mlo = Math.Min(w.Y, mhi - 5);
				if (north) mhi = Math.Max(w.Y, mlo + 5);
				if (cbMatLock != null && cbMatLock.Checked && (west || east) && (north || south))
				{
					float ratio = matBounds0.Width / matBounds0.Height, nw = mr - ml, nh = mhi - mlo;
					if (nw / ratio > nh) nh = nw / ratio; else nw = nh * ratio;
					if (west) ml = mr - nw; else mr = ml + nw;
					if (south) mlo = mhi - nh; else mhi = mlo + nh;
				}
				GPoint wo = core.WorkingOffset;
				WorkMaterial.SetBounds(new RectangleF(ml + wo.X, mlo + wo.Y, mr - ml, mhi - mlo));
				return;
			}
			if (drag == Drag.MoveMat)
			{
				float mx = w.X - matLast.X, my = w.Y - matLast.Y;
				WorkMaterial.Translate(mx, my); matLast = w;
				if (grouped && hasDesign) MoveDesigns(mx, my);   // grouped: the designs go with the material
				return;
			}
			RectangleF r = dragStartRect;
			float dx = w.X - dragStartWork.X, dy = w.Y - dragStartWork.Y;
			PointF c0 = new PointF(dragStartRect.X + dragStartRect.Width / 2, dragStartRect.Y + dragStartRect.Height / 2);
			if (drag == Drag.Rotate)
			{
				float a = (float)(Math.Atan2(w.Y - c0.Y, w.X - c0.X) * 180.0 / Math.PI) - 90f;
				if ((Control.ModifierKeys & Keys.Control) != 0) a = (float)(Math.Round(a / 15.0) * 15.0);
				angle = NormAngle(a);
				Sync(true);
				return;
			}
			if (drag == Drag.Move)
			{
				r.X += dx; r.Y += dy;
				if (grouped)
				{
					float gx = r.X - rect.X, gy = r.Y - rect.Y;   // the rest of the group follows the one being dragged
					foreach (Item o in slots) if (o != null) o.Rect = new RectangleF(o.Rect.X + gx, o.Rect.Y + gy, o.Rect.Width, o.Rect.Height);
					if (WorkMaterial.Has) WorkMaterial.Translate(gx, gy);
				}
			}
			else
			{
				PointF lq = Rot(new PointF(w.X - c0.X, w.Y - c0.Y), -angle);
				w = new PointF(lq.X + c0.X, lq.Y + c0.Y);   // pointer in the design's own (unrotated) frame
				float l = r.Left, b = r.Top, rt = r.Right, tp = r.Bottom;
				bool west = drag == Drag.W || drag == Drag.NW || drag == Drag.SW, east = drag == Drag.E || drag == Drag.NE || drag == Drag.SE;
				bool north = drag == Drag.N || drag == Drag.NE || drag == Drag.NW, south = drag == Drag.S || drag == Drag.SE || drag == Drag.SW;
				if (west) l = Math.Min(w.X, rt - 1);
				if (east) rt = Math.Max(w.X, l + 1);
				if (south) b = Math.Min(w.Y, tp - 1);
				if (north) tp = Math.Max(w.Y, b + 1);
				if (cbLock.Checked)
				{
					float ratio = orig.Width / orig.Height;
					bool corner = (west || east) && (north || south);
					if (corner)
					{
						float nw = rt - l, nh = tp - b;
						if (nw / ratio > nh) nh = nw / ratio; else nw = nh * ratio;
						if (west) l = rt - nw; else rt = l + nw;
						if (south) b = tp - nh; else tp = b + nh;
					}
					else if (west || east) { float nh = (rt - l) / ratio; float cy = (dragStartRect.Top + dragStartRect.Bottom) / 2; b = cy - nh / 2; tp = cy + nh / 2; }
					else { float nw = (tp - b) * ratio; float cx = (dragStartRect.Left + dragStartRect.Right) / 2; l = cx - nw / 2; rt = cx + nw / 2; }
				}
				r = new RectangleF(l, b, rt - l, tp - b);
				PointF nc = Rot(new PointF(r.X + r.Width / 2 - c0.X, r.Y + r.Height / 2 - c0.Y), angle);   // keep the opposite corner still in the world
				r.X = c0.X + nc.X - r.Width / 2; r.Y = c0.Y + nc.Y - r.Height / 2;
			}
			rect = r;
			Sync(true);
		}

		// ------------------------------------------------------------ apply

		private static readonly Regex Axis = new Regex(@"([XYIJxyij])\s*(-?\d*\.?\d+)", RegexOptions.Compiled);
		private static readonly Regex G91 = new Regex(@"\bG0*91(?![\.\d])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
		private static readonly Regex G90 = new Regex(@"\bG0*90(?![\.\d])", RegexOptions.Compiled | RegexOptions.IgnoreCase);

		private void ApplyToJob()
		{
			if (!hasDesign) return;
			if (!core.CanLoadNewFile) { MessageBox.Show("Wait until the current job or load has finished.", "Plate view"); return; }
			string path = WriteTransformed();
			if (path != null) { selfPath = path; selfLoadUntil = DateTime.UtcNow.AddSeconds(4); core.OpenFile(path); }
		}

			private static readonly Regex SWord = new Regex(@"(?<![A-Za-z])S\s*(-?\d*\.?\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
		private static readonly Regex MOff = new Regex(@"\bM0*5(?![\.\d])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
		private static readonly Regex MOn = new Regex(@"\bM0*[34](?![\.\d])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
		private static readonly Regex GMot = new Regex(@"\bG0*([0-3])(?![\.\d])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
		private static readonly Regex G1Word = new Regex(@"\bG0*1(?![\.\d])", RegexOptions.Compiled | RegexOptions.IgnoreCase);

		// laser state tracked from the text: modal S and M3/M4 (on) / M5 (off)
		private static void ParseLaser(string body, ref float sv, ref bool on)
		{
			if (string.IsNullOrEmpty(body)) return;
			if (MOn.IsMatch(body)) on = true;
			if (MOff.IsMatch(body)) on = false;
			Match m = SWord.Match(body);
			float v;
			if (m.Success && float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) sv = v;
		}

		private static readonly Regex DrawMove = new Regex(@"\bG0*[123](?![\.\d])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
	private static readonly Regex RapidMove = new Regex(@"\bG0*0(?![\.\d])", RegexOptions.Compiled | RegexOptions.IgnoreCase);

	private static bool IsOriginMove(string body)
	{
		if (!RapidMove.IsMatch(body)) return false;
		MatchCollection mc = Axis.Matches(body);
		int n = 0;
		foreach (Match m in mc)
		{
			char ch = char.ToUpperInvariant(m.Groups[1].Value[0]);
			if (ch != 'X' && ch != 'Y') return false;
			if (Math.Abs(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) > 0.0005) return false;
			n++;
		}
		return n > 0;
	}

		private string WriteTransformed()
		{
			try
			{
				List<Item> all = new List<Item>();
				for (int i = 0; i < slots.Count; i++) all.Add(slots[i] ?? ReadFields());
				bool rmBg = cbBg != null && cbBg.Checked;
				StringBuilder sb = new StringBuilder();
				foreach (Item it in all) if (it.Src.Count > 0) AppendItem(sb, it, rmBg);
				if (sb.Length == 0) return null;
				string last = Settings.GetObject<string>("Core.LastOpenFile", null);
				string name = string.IsNullOrEmpty(last) ? "job" : Path.GetFileNameWithoutExtension(last).Replace("_placed", "");
				string path = Path.Combine(Path.GetTempPath(), name + "_placed.nc");
				File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
				return path;
			}
			catch (Exception ex) { MessageBox.Show("Could not write the placed G-code: " + ex.Message, "Plate view"); return null; }
		}


		// writes one design, moved / scaled / rotated (and mirrored) to where it sits on the plate
		private void AppendItem(StringBuilder sb, Item it, bool rmBg)
		{
			List<string> src = it.Src; RectangleF rect = it.Rect, orig = it.Orig; float angle = it.Angle;
				float sx = rect.Width / orig.Width, sy = rect.Height / orig.Height;
				RectangleF rc = rect, og = orig;
				PointF cen = it.Ctr;
				double ca = Math.Cos(angle * Math.PI / 180), sa = Math.Sin(angle * Math.PI / 180);
				float fx = it.FlipH ? -1f : 1f, fy = it.FlipV ? -1f : 1f;   // mirror in the design's own frame, then rotate
				Func<float, float, PointF> T = delegate (float x, float yy)
				{
					float dx = (rc.X + (x - og.X) * sx - cen.X) * fx, dy = (rc.Y + (yy - og.Y) * sy - cen.Y) * fy;
					return new PointF((float)(cen.X + dx * ca - dy * sa), (float)(cen.Y + dx * sa + dy * ca));
				};
				Func<float, float, PointF> V = delegate (float x, float yy)
				{
					float dx = x * sx * fx, dy = yy * sy * fy;
					return new PointF((float)(dx * ca - dy * sa), (float)(dx * sa + dy * ca));
				};
				int firstDraw = -1, lastDraw = -1;
				for (int k = 0; k < src.Count; k++)
				{
					string b0 = src[k]; int c1 = b0.IndexOfAny(new[] { ';', '(' }); if (c1 >= 0) b0 = b0.Substring(0, c1);
					if (DrawMove.IsMatch(b0)) { if (firstDraw < 0) firstDraw = k; lastDraw = k; }
				}
				bool rel = false;
				float sMod = -1; bool lOn = true; int mot = 0;
				float cx = 0, cy = 0;   // current point in the file's own coordinates
				for (int li = 0; li < src.Count; li++)
				{
					string line = src[li], body = line, tail = "";
					int ci = line.IndexOfAny(new[] { ';', '(' });
					if (ci >= 0) { body = line.Substring(0, ci); tail = line.Substring(ci); }
					if (G91.IsMatch(body)) rel = true; else if (G90.IsMatch(body)) rel = false;
					ParseLaser(body, ref sMod, ref lOn);
					foreach (Match gm in GMot.Matches(body)) mot = int.Parse(gm.Groups[1].Value);
					bool skip = Regex.IsMatch(body, @"\bG(92|10)\b", RegexOptions.IgnoreCase);
					// the start/end "go to X0 Y0" moves are the work origin: they never move, scale or rotate with the design
					if (!rel && (li < firstDraw || li > lastDraw) && IsOriginMove(body)) { skip = true; cx = 0; cy = 0; }
					if (!skip)
					{
						MatchCollection mc = Axis.Matches(body);
						if (mc.Count > 0)
						{
							bool hx = false, hy = false, hi = false, hj = false; float vx = 0, vy = 0, vi = 0, vj = 0;
							foreach (Match m in mc)
							{
								float v = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
								switch (char.ToUpperInvariant(m.Groups[1].Value[0]))
								{
									case 'X': hx = true; vx = v; break;
									case 'Y': hy = true; vy = v; break;
									case 'I': hi = true; vi = v; break;
									default: hj = true; vj = v; break;
								}
							}
							string add = "";
							if (hx || hy)
							{
								PointF t;
								if (!rel) { float ax = hx ? vx : cx, ay = hy ? vy : cy; t = T(ax, ay); cx = ax; cy = ay; }
								else { float dx = hx ? vx : 0, dy = hy ? vy : 0; t = V(dx, dy); cx += dx; cy += dy; }
								add += " X" + t.X.ToString("0.###", CultureInfo.InvariantCulture) + " Y" + t.Y.ToString("0.###", CultureInfo.InvariantCulture);
							}
							if (hi || hj)
							{
								PointF t = V(vi, vj);
								add += " I" + t.X.ToString("0.###", CultureInfo.InvariantCulture) + " J" + t.Y.ToString("0.###", CultureInfo.InvariantCulture);
							}
							body = Axis.Replace(body, "").TrimEnd() + add;
							if ((it.FlipH ^ it.FlipV) && (mot == 2 || mot == 3))   // a mirror reverses the turning direction of arcs
								body = Regex.Replace(body, @"\bG0*([23])(?![\.\d])", m2 => m2.Groups[1].Value == "2" ? "G3" : "G2");
							float sEff = sMod;
							if (rmBg && (hx || hy) && mot >= 1 && mot <= 3)
							{
								// blank background (laser at S0) is travelled with a rapid, not scanned; every move keeps an explicit G word so nothing depends on the modal state
								bool burn = lOn && sEff != 0;
								bool explicitG = DrawMove.IsMatch(body) || RapidMove.IsMatch(body);
								if (mot == 1 && !burn) body = explicitG ? G1Word.Replace(body, "G0", 1) : "G0 " + body.TrimStart();
								else if (!explicitG) body = "G" + mot + " " + body.TrimStart();
							}
						}
					}
					sb.Append(body).Append(tail).Append("\r\n");
				}
		}

		private class DoubleBufferedPanel : Panel
		{
			public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; SetStyle(ControlStyles.Selectable, true); TabStop = true; }
		}
	}
}
