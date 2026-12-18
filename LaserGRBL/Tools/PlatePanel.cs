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
		private readonly Timer tick = new Timer();

		private Brush hudBrush = new SolidBrush(Theme.Dim), textBrush = new SolidBrush(Theme.Text);
		private bool hasDesign, dirty = true, updating, noInk;
		private RectangleF orig, rect;
		private readonly List<PointF[]> strokes = new List<PointF[]>();
		private bool outsideMaterial;

		private enum Drag { None, Move, NW, N, NE, E, SE, S, SW, W, Rotate, MoveMat }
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

		private PlatePanel(GrblCore c)
		{
			core = c;
			Font = Theme.Small;
			BackColor = Theme.Panel;
			ForeColor = Theme.Text;

			side = new Panel(); side.Dock = DockStyle.Right; side.Width = 280; side.AutoScroll = true; side.BackColor = BackColor;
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
			tick.Tick += delegate { if (dirty && !WorkArea.Busy) ReloadIfNeeded(); UpdateMatLabel(); UpdateSimLabel(); AutoApplyTick(); canvas.Invalidate(); };
		}

		private void ApplyTheme()
		{
			if (IsHandleCreated && InvokeRequired) { try { BeginInvoke(new Action(ApplyTheme)); } catch { } return; }
			BackColor = Theme.Panel; ForeColor = Theme.Text; canvas.BackColor = Theme.Canvas; lblEmpty.ForeColor = Theme.Dim;
			hudBrush.Dispose(); textBrush.Dispose(); hudBrush = new SolidBrush(Theme.Dim); textBrush = new SolidBrush(Theme.Text);
			Theme.Style(side);
			if (hasDesign) { BuildBitmap(); simDirty = true; }   // the design is drawn in theme-dependent colours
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
			Label l = new Label(); l.Text = s; l.Location = new Point(8, y); l.Size = new Size(248, h);
			if (bold) l.Font = new Font(Font, FontStyle.Bold);
			side.Controls.Add(l); y += h + 2; return l;
		}
		private NumericUpDown Num(string label)
		{
			Label l = new Label(); l.Text = label; l.Location = new Point(8, y + 3); l.Size = new Size(84, 20); side.Controls.Add(l);
			NumericUpDown n = new NumericUpDown(); n.DecimalPlaces = 1; n.Minimum = -3000; n.Maximum = 3000; n.Increment = 1;
			n.Location = new Point(96, y); n.Size = new Size(100, 22); side.Controls.Add(n);
			Label mm = new Label(); mm.Text = "mm"; mm.Location = new Point(202, y + 3); mm.Size = new Size(40, 20); side.Controls.Add(mm);
			y += 28; return n;
		}
		private Button Btn(string text, int col, Action a, int width = 120)
		{
			Button b = new Button(); b.Text = text; b.FlatStyle = FlatStyle.System; b.Size = new Size(width, 28);
			b.Location = new Point(8 + col * 128, y); b.Click += delegate { a(); }; side.Controls.Add(b); return b;
		}

		private void Section(string title)
		{
			y += 10;
			Label l = AddLabel(title, true, 18); l.Tag = "h";
			Panel ln = new Panel(); ln.Tag = "line"; ln.Location = new Point(8, y); ln.Size = new Size(256, 1); side.Controls.Add(ln); y += 9;
		}

		private Label Hint(string text, int h) { Label l = AddLabel(text, false, h); l.Tag = "dim"; return l; }

		private CheckBox Check(string text, string key, bool def, Action<bool> after)
		{
			CheckBox c = new CheckBox(); c.Text = text; c.Location = new Point(8, y); c.Size = new Size(262, 22);
			bool v = def;
			if (key != null) { try { v = Settings.GetObject<bool>(key, def); } catch { v = def; } }
			c.Checked = v;
			c.Click += delegate { if (key != null) { try { Settings.SetObject(key, c.Checked); } catch { } } if (after != null) after(c.Checked); };
			side.Controls.Add(c); y += 26; return c;
		}

		private void BuildSide()
		{
			y = 0;
			// ---------------------------------------------------------------- position, size
			Section("POSITION & SIZE");
			nX = Num("Center X"); nY = Num("Center Y"); nW = Num("Width"); nH = Num("Height");
			nX.ValueChanged += delegate { if (!updating) { rect.X = (float)nX.Value - rect.Width / 2; Sync(true); } };
			nY.ValueChanged += delegate { if (!updating) { rect.Y = (float)nY.Value - rect.Height / 2; Sync(true); } };
			nW.ValueChanged += delegate { if (updating || nW.Value < 1 || !hasDesign) return; float w = (float)nW.Value; SetSize(w, cbLock.Checked ? w * orig.Height / orig.Width : rect.Height); };
			nH.ValueChanged += delegate { if (updating || nH.Value < 1 || !hasDesign) return; float h = (float)nH.Value; SetSize(cbLock.Checked ? h * orig.Width / orig.Height : rect.Width, h); };
			cbLock = new CheckBox(); cbLock.Text = "Keep proportions"; cbLock.Checked = true; cbLock.Location = new Point(8, y); cbLock.Size = new Size(240, 22); side.Controls.Add(cbLock); y += 26;

			// ---------------------------------------------------------------- rotation
			Section("ROTATION");
			Label la = new Label(); la.Text = "Angle"; la.Location = new Point(8, y + 3); la.Size = new Size(84, 20); side.Controls.Add(la);
			nA = new NumericUpDown(); nA.DecimalPlaces = 1; nA.Minimum = -180; nA.Maximum = 180; nA.Increment = 1; nA.Location = new Point(96, y); nA.Size = new Size(100, 22); side.Controls.Add(nA);
			Label lad = new Label(); lad.Text = "deg"; lad.Location = new Point(202, y + 3); lad.Size = new Size(40, 20); side.Controls.Add(lad); y += 28;
			tbA = new TrackBar(); tbA.Minimum = -180; tbA.Maximum = 180; tbA.TickFrequency = 45; tbA.AutoSize = false; tbA.Location = new Point(8, y); tbA.Size = new Size(256, 30); side.Controls.Add(tbA); y += 32;
			nA.ValueChanged += delegate { if (updating || !hasDesign) return; angle = (float)nA.Value; Sync(true); };
			tbA.ValueChanged += delegate { if (updating || !hasDesign) return; angle = tbA.Value; Sync(true); };
			Btn("Rotate -90", 0, delegate { if (hasDesign) { angle = NormAngle(angle - 90); Sync(true); } }); Btn("Rotate +90", 1, delegate { if (hasDesign) { angle = NormAngle(angle + 90); Sync(true); } }); y += 32;
			Hint("Or drag the green handle above the design. Hold Ctrl to snap to 15\u00B0.", 30);

			// ---------------------------------------------------------------- arrange
			Section("ARRANGE");
			Btn("Center on plate", 0, CenterOnPlate); Btn("Center on material", 1, CenterOnMaterial); y += 32;
			Btn("Fit to plate", 0, delegate { FitTo(PlateOnly()); }); Btn("Fit to material", 1, delegate { RectangleF b = WorkMaterial.BoundsWork(core.WorkingOffset); if (WorkMaterial.Has) FitTo(b); else NoMaterial(); }); y += 32;
			Btn("Bottom-left of plate", 0, delegate { if (!hasDesign) return; RectangleF p = PlateOnly(), rb = RotBox(); rect.X += p.X - rb.X; rect.Y += p.Y - rb.Y; Sync(true); }); Btn("Reset", 1, delegate { if (!hasDesign) return; rect = orig; angle = 0; Sync(true); }); y += 36;
			lblInfo = AddLabel("", false, 70); lblInfo.Tag = "dim"; y += 2;

			// ---------------------------------------------------------------- job
			Section("JOB");
			cbLive = Check("Live: laser head follows the design", "TTS5S.Live", true, null);
			liveActive = cbLive.Checked;
			cbLive.CheckedChanged += delegate
			{
				if (!cbLive.Checked) { if (liveActive) { liveActive = false; HomeHead(); } return; }
				liveActive = true; LiveJog(true);   // the head only moves once the work area is calibrated, always inside its limits
			};
			cbAuto = Check("Apply changes to the job automatically", "TTS5S.AutoApply", true, delegate (bool on) { if (on && hasDesign) QueueApply(); });
			cbBg = Check("Remove image background", "TTS5S.RemoveBg", true, delegate (bool on) { if (hasDesign) QueueApply(); });
			cbReturn = Check("Return to work origin after the job", null, LaserExtras.ReturnToOrigin, delegate (bool on) { LaserExtras.ReturnToOrigin = on; });
			LaserExtras.ReturnChanged += delegate { cbReturn.Checked = LaserExtras.ReturnToOrigin; };
			y += 4;
			Btn("Apply to job", 0, ApplyToJob); Btn("Delete design", 1, DeleteDesign); y += 34;

			// ---------------------------------------------------------------- work material
			Section("WORK MATERIAL");
			Btn("Rectangle...", 0, MaterialRect); Btn("Outline (gamepad)", 1, StartOutline); y += 32;
			Btn("Add point here", 0, delegate { AddPointHere(); }); Btn("Undo point", 1, WorkMaterial.Undo); y += 32;
			Btn("Finish outline", 0, FinishOutline); Btn("Delete material", 1, DeleteMaterial); y += 34;
			cbBeam = Check("Laser on (low power) while outlining", "TTS5S.OutlineBeam", true, null);
			lblMat = AddLabel("", false, 56); lblMat.Tag = "dim"; y += 2;
			Btn("Trace outline (min power)", 0, LaserExtras.TraceMaterial, 248); y += 34;

			// ---------------------------------------------------------------- line spacing preview
			Section("LINE SPACING PREVIEW");
			cbSim = new CheckBox(); cbSim.Text = "Show the engraving as scan lines"; cbSim.Location = new Point(8, y); cbSim.Size = new Size(262, 22);
			cbSim.CheckedChanged += delegate { simDirty = true; canvas.Invalidate(); };
			side.Controls.Add(cbSim); y += 28;
			nLine = Num("Line spacing"); nSpot = Num("Spot size");
			foreach (NumericUpDown nn in new[] { nLine, nSpot }) { nn.DecimalPlaces = 2; nn.Increment = 0.01m; nn.Maximum = 2m; nn.Minimum = 0.02m; }
			nLine.Value = 0.10m;
			try { nSpot.Value = (decimal)Math.Max(0.02f, Math.Min(2f, Settings.GetObject<float>("TTS5S.SpotMm", 0.1f))); } catch { nSpot.Value = 0.10m; }
			nLine.ValueChanged += delegate { simDirty = true; if (cbSim.Checked) canvas.Invalidate(); };
			nSpot.ValueChanged += delegate { try { Settings.SetObject("TTS5S.SpotMm", (float)nSpot.Value); } catch { } simDirty = true; if (cbSim.Checked) canvas.Invalidate(); };
			Btn("0.05 mm", 0, delegate { nLine.Value = 0.05m; cbSim.Checked = true; }); Btn("0.10 mm", 1, delegate { nLine.Value = 0.10m; cbSim.Checked = true; }); y += 32;
			Btn("0.20 mm", 0, delegate { nLine.Value = 0.20m; cbSim.Checked = true; }); Btn("0.30 mm", 1, delegate { nLine.Value = 0.30m; cbSim.Checked = true; }); y += 32;
			lblSim = AddLabel("", false, 96); lblSim.Tag = "dim"; y += 4;

			// ---------------------------------------------------------------- text, workspace
			Section("TEXT & WORKSPACE");
			Btn("Add text / font...", 0, delegate { TextForm.Open(FindForm(), core); }, 248); y += 32;
			Btn("Save workspace...", 0, SaveWs); Btn("Open workspace...", 1, OpenWs); y += 36;
			Hint("Scroll to zoom, middle-drag to pan. Click an item, then Delete or the arrow keys. The work origin (X0 Y0) never moves when you place a design.", 60);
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
			lblMat.ForeColor = WorkMaterial.Capturing ? Color.DarkOrange : Theme.Text;
		}

		private void ShowContext(Point m)
		{
			ContextMenuStrip cm = new ContextMenuStrip();
			Drag h = Hit(m);
			bool onMat = WorkMaterial.Has && WorkMaterial.Contains(ToWork(m), core.WorkingOffset);
			if (h != Drag.None)
			{
				cm.Items.Add("Delete design", null, delegate { DeleteDesign(); });
				ToolStripMenuItem bg = new ToolStripMenuItem("Remove image background"); bg.Checked = cbBg.Checked; bg.CheckOnClick = true;
				bg.Click += delegate { cbBg.Checked = bg.Checked; try { Settings.SetObject("TTS5S.RemoveBg", cbBg.Checked); } catch { } QueueApply(); };
				cm.Items.Add(bg);
				cm.Items.Add(new ToolStripSeparator());
				cm.Items.Add("Center on plate", null, delegate { CenterOnPlate(); });
				if (WorkMaterial.Has) cm.Items.Add("Center on material", null, delegate { CenterOnMaterial(); });
				cm.Items.Add("Fit to plate", null, delegate { FitTo(PlateOnly()); });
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
			if (MessageBox.Show("Remove the design from the job?", "Delete design", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
			try
			{
				string path = Path.Combine(Path.GetTempPath(), "empty_job.nc");
				File.WriteAllText(path, "G90 G21\r\n", new UTF8Encoding(false));
				applyDue = DateTime.MaxValue;
				core.OpenFile(path);
			}
			catch (Exception ex) { MessageBox.Show("Could not clear the job: " + ex.Message, "Delete design"); }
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
				dlg.Filter = "Laser workspace (*.lgws)|*.lgws"; dlg.InitialDirectory = WsDir(); dlg.FileName = "workspace"; dlg.DefaultExt = "lgws";
				if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
				try
				{
					CultureInfo ic = CultureInfo.InvariantCulture;
					StringBuilder sb = new StringBuilder();
					sb.Append("TTS5S-WORKSPACE 1\r\n");
					sb.AppendFormat(ic, "area={0};{1};{2}\r\n", WorkArea.SavedW, WorkArea.SavedH, WorkArea.Buffer);
					sb.Append("material=").Append(WorkMaterial.Serialize()).Append("\r\n");
					if (hasDesign && src.Count > 0)
					{
						sb.AppendFormat(ic, "rect={0};{1};{2};{3}\r\n", rect.X, rect.Y, rect.Width, rect.Height);
						sb.AppendFormat(ic, "angle={0}\r\n", angle);
						sb.Append("[gcode]\r\n");
						foreach (string l in src) sb.Append(l).Append("\r\n");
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
				dlg.Filter = "Laser workspace (*.lgws)|*.lgws"; dlg.InitialDirectory = WsDir();
				if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
				try
				{
					CultureInfo ic = CultureInfo.InvariantCulture;
					string[] lines = File.ReadAllLines(dlg.FileName);
					if (lines.Length == 0 || !lines[0].StartsWith("TTS5S-WORKSPACE")) { MessageBox.Show("That is not a workspace file.", "Workspace"); return; }
					string mat = ""; RectangleF r = RectangleF.Empty; float ang = 0, aw = 0, ah = 0, ab = 10; bool haveRect = false;
					List<string> g = new List<string>();
					bool inCode = false;
					for (int i = 1; i < lines.Length; i++)
					{
						string l = lines[i];
						if (inCode) { g.Add(l); continue; }
						if (l == "[gcode]") { inCode = true; continue; }
						int eq = l.IndexOf('='); if (eq < 0) continue;
						string k = l.Substring(0, eq), v = l.Substring(eq + 1);
						string[] f = v.Split(';');
						if (k == "material") mat = v;
						else if (k == "angle") float.TryParse(v, NumberStyles.Float, ic, out ang);
						else if (k == "area" && f.Length >= 3) { float.TryParse(f[0], NumberStyles.Float, ic, out aw); float.TryParse(f[1], NumberStyles.Float, ic, out ah); float.TryParse(f[2], NumberStyles.Float, ic, out ab); }
						else if (k == "rect" && f.Length >= 4) { float a, b, c, d; if (float.TryParse(f[0], NumberStyles.Float, ic, out a) && float.TryParse(f[1], NumberStyles.Float, ic, out b) && float.TryParse(f[2], NumberStyles.Float, ic, out c) && float.TryParse(f[3], NumberStyles.Float, ic, out d)) { r = new RectangleF(a, b, c, d); haveRect = true; } }
					}
					if (g.Count > 0 && !core.CanLoadNewFile) { MessageBox.Show("Wait until the current job or load has finished.", "Workspace"); return; }
					if (aw > 1 && ah > 1) WorkArea.SetSaved(aw, ah, ab);
					WorkMaterial.Load(mat);
					if (g.Count > 0)
					{
						string path = Path.Combine(Path.GetTempPath(), "workspace_job.nc");
						File.WriteAllText(path, string.Join("\r\n", g.ToArray()) + "\r\n", new UTF8Encoding(false));
						havePending = haveRect; pendRect = r; pendAngle = ang;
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

		private void ReloadIfNeeded()
		{
			if (!dirty) return;
			dirty = false;
			if (DateTime.UtcNow < selfLoadUntil) return;   // that was our own placed file: keep the placement, angle and source
			strokes.Clear();
			src.Clear();
			hasDesign = false;
			angle = 0;
			try { hasDesign = LoadDesign(); } catch { hasDesign = false; }
			if (!hasDesign && designBmp != null) { designBmp.Dispose(); designBmp = null; }
			if (hasDesign)
			{
rect = orig;
				try { foreach (GrblCommand cmd in core.LoadedFile) src.Add(cmd.Command ?? ""); } catch { }
				BuildBitmap();
			}
			applyDue = DateTime.MaxValue;
			bool restored = false;
			if (hasDesign && havePending) { rect = pendRect; angle = pendAngle; restored = true; }
			havePending = false;
			Sync(false);
			if (restored) applyDue = DateTime.UtcNow.AddMilliseconds(700);   // put the stored placement into the job
		}

		// Redraws the design the way the laser would: separate horizontal lines every "spacing" mm, each as wide as the spot.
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

		private void BuildBitmap()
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
					// stronger burn = stronger contrast against the plate: bright on the dark plate, dark on the light plate
					int v = Theme.Dark ? 140 + (115 * i) / (pens.Length - 1) : 175 - (155 * i) / (pens.Length - 1);
					pens[i] = new Pen(Color.FromArgb(255, v, Math.Min(255, v + 6), Math.Min(255, v + 14)), 1.2f);
				}
				using (Graphics g = Graphics.FromImage(bmp))
				{
					g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
					bool rel = false; float x = 0, y0 = 0, sv = -1; int motion = 0; bool lon = true;
					float top = orig.Y + orig.Height;
					foreach (GrblCommand cmd in core.LoadedFile)
					{
						float px = x, py = y0;
						string tx = cmd.Command ?? ""; int cc = tx.IndexOfAny(new[] { ';', '(' }); if (cc >= 0) tx = tx.Substring(0, cc);
						ParseLaser(tx, ref sv, ref lon);
						if (!WorkArea.ParseMove(cmd.Command, ref rel, ref x, ref y0, ref motion)) continue;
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
					if (detSpacing >= 0.02f && detSpacing <= 2f) nLine.Value = (decimal)Math.Round(detSpacing, 2);
				}
			}
			catch { if (designBmp != null) { designBmp.Dispose(); designBmp = null; } noInk = true; }
		}

		private bool LoadDesign()
		{
			if (core.LoadedFile == null || core.LoadedFile.Count == 0) return false;
			float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
			bool rel = false; float x = 0, y0 = 0; int motion = 0;
			maxS = 1;
			float sv = -1; bool lon = true;   // modal S and laser on/off: blank (S0) background is not part of the design
			List<PointF> cur = null;
			int n = core.LoadedFile.Count, stride = Math.Max(1, n / 20000), i = 0;
			foreach (GrblCommand cmd in core.LoadedFile)
			{
				i++;
				float px = x, py = y0;
				string tx = cmd.Command ?? ""; int cc = tx.IndexOfAny(new[] { ';', '(' }); if (cc >= 0) tx = tx.Substring(0, cc);
				ParseLaser(tx, ref sv, ref lon);
				if (!WorkArea.ParseMove(cmd.Command, ref rel, ref x, ref y0, ref motion)) continue;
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

			// design
			if (hasDesign)
			{
				RectangleF rbx = RotBox();
				bool bad = outsideMaterial || rbx.Left < p.Left - 0.05f || rbx.Right > p.Right + 0.05f || rbx.Top < p.Top - 0.05f || rbx.Bottom > p.Bottom + 0.05f;
				Bitmap shown = designBmp;
				if (cbSim.Checked && designBmp != null) { if (simDirty || simBmp == null) BuildSim(); if (simBmp != null) shown = simBmp; }
				if (shown != null)
				{
					PointF cs0 = ToScr(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
					float dw = rect.Width * scale, dh = rect.Height * scale;
					System.Drawing.Drawing2D.GraphicsState gs = g.Save();
					g.TranslateTransform(cs0.X, cs0.Y);
					g.RotateTransform(-angle);
					g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
					g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
					g.DrawImage(shown, new RectangleF(-dw / 2, -dh / 2, dw, dh), new RectangleF(1, 1, shown.Width - 2, shown.Height - 2), GraphicsUnit.Pixel);
					g.Restore(gs);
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
			g.DrawString(hud, Font, hudBrush, 8, canvas.Height - 38);
			g.DrawString(WorkArea.Calibrated ? "Scroll = zoom, middle-drag = pan, Home = reset view. Double-click an empty spot to move the head there (laser off). Click an item then Delete / arrows." : "Calibrate the work area to enable click-to-move.", Font, hudBrush, 8, canvas.Height - 20);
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

		private void CanvasDown(object s, MouseEventArgs e)
		{
			canvas.Focus();
			if (e.Button == MouseButtons.Middle) { panning = true; panFrom = e.Location; pan0 = new PointF(panX, panY); canvas.Cursor = Cursors.Hand; return; }
			if (e.Button != MouseButtons.Left) { drag = Drag.None; return; }
			drag = Hit(e.Location); dragStartWork = ToWork(e.Location); dragStartRect = rect;
			bool wasM = matSelected, wasD = designSelected;
			designSelected = drag != Drag.None;
			matSelected = drag == Drag.None && WorkMaterial.Has && WorkMaterial.Contains(dragStartWork, core.WorkingOffset);   // click the material to select it: drag moves it, Delete removes it
			if (matSelected) { drag = Drag.MoveMat; matLast = dragStartWork; }
			if (wasM != matSelected || wasD != designSelected) { canvas.Invalidate(); UpdateMatLabel(); }
		}

		private void CanvasUp(object s, MouseEventArgs e) { if (panning) { panning = false; canvas.Cursor = Cursors.Default; return; } if (drag == Drag.MoveMat) { WorkMaterial.Commit(); drag = Drag.None; return; } if (e.Button == MouseButtons.Right) { ShowContext(e.Location); return; } if (drag != Drag.None) { LiveJog(true); drag = Drag.None; QueueApply(); } drag = Drag.None; }

		private void CanvasMove(object s, MouseEventArgs e)
		{
if (panning) { panX = pan0.X + (e.X - panFrom.X); panY = pan0.Y + (e.Y - panFrom.Y); canvas.Invalidate(); return; }
			if (drag == Drag.None)
			{
				Drag h = Hit(e.Location);
				canvas.Cursor = (h == Drag.None && WorkMaterial.Has && WorkMaterial.Contains(ToWork(e.Location), core.WorkingOffset)) ? Cursors.SizeAll : h == Drag.Rotate ? Cursors.Hand : h == Drag.Move ? Cursors.SizeAll : h == Drag.None ? Cursors.Default :
					(h == Drag.N || h == Drag.S) ? Cursors.SizeNS : (h == Drag.E || h == Drag.W) ? Cursors.SizeWE :
					(h == Drag.NW || h == Drag.SE) ? Cursors.SizeNWSE : Cursors.SizeNESW;
				return;
			}
			if (e.Button != MouseButtons.Left) { drag = Drag.None; return; }
PointF w = ToWork(e.Location);
			if (drag == Drag.MoveMat) { WorkMaterial.Translate(w.X - matLast.X, w.Y - matLast.Y); matLast = w; return; }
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
			if (drag == Drag.Move) { r.X += dx; r.Y += dy; }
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
			if (path != null) { selfLoadUntil = DateTime.UtcNow.AddSeconds(4); core.OpenFile(path); }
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
				if (src.Count == 0) return null;
				float sx = rect.Width / orig.Width, sy = rect.Height / orig.Height;
				RectangleF rc = rect, og = orig;
				PointF cen = Ctr;
				double ca = Math.Cos(angle * Math.PI / 180), sa = Math.Sin(angle * Math.PI / 180);
				Func<float, float, PointF> T = delegate (float x, float yy)
				{
					float dx = rc.X + (x - og.X) * sx - cen.X, dy = rc.Y + (yy - og.Y) * sy - cen.Y;
					return new PointF((float)(cen.X + dx * ca - dy * sa), (float)(cen.Y + dx * sa + dy * ca));
				};
				Func<float, float, PointF> V = delegate (float x, float yy)
				{
					float dx = x * sx, dy = yy * sy;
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
				bool rmBg = cbBg != null && cbBg.Checked;
				float cx = 0, cy = 0;   // current point in the file's own coordinates
				StringBuilder sb = new StringBuilder();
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
							if (rmBg && (hx || hy) && mot >= 1 && mot <= 3)
							{
								// blank background (laser at S0) is travelled with a rapid, not scanned; every move keeps an explicit G word so nothing depends on the modal state
								bool burn = lOn && sMod != 0;
								bool explicitG = DrawMove.IsMatch(body) || RapidMove.IsMatch(body);
								if (mot == 1 && !burn) body = explicitG ? G1Word.Replace(body, "G0", 1) : "G0 " + body.TrimStart();
								else if (!explicitG) body = "G" + mot + " " + body.TrimStart();
							}
						}
					}
					sb.Append(body).Append(tail).Append("\r\n");
				}
				string last = Settings.GetObject<string>("Core.LastOpenFile", null);
				string name = string.IsNullOrEmpty(last) ? "job" : Path.GetFileNameWithoutExtension(last).Replace("_placed", "");
				string path = Path.Combine(Path.GetTempPath(), name + "_placed.nc");
				File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
				return path;
			}
			catch (Exception ex) { MessageBox.Show("Could not write the placed G-code: " + ex.Message, "Plate view"); return null; }
		}

		private class DoubleBufferedPanel : Panel
		{
			public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; SetStyle(ControlStyles.Selectable, true); TabStop = true; }
		}
	}
}
