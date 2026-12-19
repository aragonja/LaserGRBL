// Two Trees TTS-5S Pro additions for LaserGRBL (GPLv3, same as LaserGRBL).
//  - Second bottom bar: focus beam on/off with power slider, job power override buttons, gamepad status
//  - Xbox-style gamepad jogging through XInput (no extra libraries)
//  - "TTS-5S Pro defaults" item in the Grbl menu
// Everything here is additive: MainForm only calls LaserExtras.Attach(...) once.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LaserGRBL
{
	internal static class LaserExtras
	{
		private const string KeyFocusTimeout = "TTS5S.FocusTimeoutMs", KeyReturn = "TTS5S.ReturnToOrigin";
		private static int focusTimeoutMs = 5 * 60 * 1000;   // focus beam switches itself off after this long (0 = never); Features > Focus auto-off
		private static DateTime focusStart, lastAssert = DateTime.MinValue;
		private static ToolStripDropDownButton ddPower;
		private static ToolStripMenuItem miJobRef;
		private static bool returnToOrigin = true;
		private static float dpadStep = 1f;                 // mm per D-pad press
		private static ToolStripDropDownButton ddStep;
		private static TrackBar tbPower;
		private static ToolStripLabel lblPower;
		private static bool powerSyncing;

		// after every job the head goes back to the work origin (0,0), which never moves unless you set a new one
		public static bool ReturnToOrigin
		{
			get { return returnToOrigin; }
			set { returnToOrigin = value; try { Settings.SetObject(KeyReturn, value); } catch { } if (ReturnChanged != null) ReturnChanged(null, EventArgs.Empty); }
		}
		public static event EventHandler ReturnChanged;
		private static readonly int[] SpeedTiers = { 300, 1500, 4000 };   // gamepad max jog speed, mm/min

		private static GrblCore core;
		private static ToolStrip bar;
		private static Control consolePanel;
		private static ToolStripButton btnFocus;
		private static ToolStripLabel lblFocus;
		private static ToolStripLabel lblPad;
		private static ToolStripButton btnArea;
		private static ToolStripLabel lblArea;
		private static Form mainForm;
		private static TrackBar tbFocus;
		private static System.Windows.Forms.Timer focusOffTimer;
		private static bool focusOn;
		private static int tier = 1;
		private static readonly string[] TierNames = { "Slow", "Normal", "Fast" };

		public static void Attach(Form form, GrblCore c, StatusStrip mainBar, ToolStripMenuItem grblMenu)
		{
			core = c;
			mainForm = form;
			try { focusTimeoutMs = Settings.GetObject<int>(KeyFocusTimeout, 5 * 60 * 1000); returnToOrigin = Settings.GetObject<bool>(KeyReturn, true); dpadStep = Settings.GetObject<float>("TTS5S.DPadStep", 1f); } catch { }
			if (dpadStep <= 0) dpadStep = 1f;

			// the feature panel replaces the G-code console in the left column (console can be brought back from Features)
			bar = new ToolStrip();
			bar.Name = "ExtraBar";
			bar.LayoutStyle = ToolStripLayoutStyle.VerticalStackWithOverflow;
			bar.GripStyle = ToolStripGripStyle.Hidden;
			bar.RenderMode = ToolStripRenderMode.System;
			bar.CanOverflow = false;
			bar.Dock = DockStyle.Fill;
			bar.BackColor = mainBar.BackColor;
			bar.ForeColor = mainBar.ForeColor;
			mainBar.BackColorChanged += delegate { bar.BackColor = mainBar.BackColor; if (tbFocus != null) tbFocus.BackColor = mainBar.BackColor; if (tbPower != null) tbPower.BackColor = mainBar.BackColor; };
			mainBar.ForeColorChanged += delegate { bar.ForeColor = mainBar.ForeColor; };

			// --- focus beam ---
			btnFocus = new ToolStripButton("● Focus laser ON");
			btnFocus.DisplayStyle = ToolStripItemDisplayStyle.Text;
			btnFocus.ToolTipText = "Turns the laser on at low power so you can focus by hand. Auto-off time: Features > Focus auto-off.";
			btnFocus.Click += delegate { SetFocus(!focusOn, true); };

			tbFocus = new TrackBar();
			tbFocus.Minimum = 1;      // 0.1 %
			tbFocus.Maximum = 50;     // 5.0 %
			tbFocus.Value = 10;       // 1.0 %
			tbFocus.TickStyle = TickStyle.None;
			tbFocus.AutoSize = false;
			tbFocus.Size = new Size(110, 22);
			tbFocus.BackColor = bar.BackColor;
			tbFocus.ValueChanged += delegate { UpdateFocusLabel(); if (focusOn) SendFocusPower(); };

			lblFocus = new ToolStripLabel();

			// --- job power override (uses LaserGRBL's own override engine) ---
			tbPower = new TrackBar();
			tbPower.Minimum = 10; tbPower.Maximum = 200; tbPower.Value = 100; tbPower.TickStyle = TickStyle.None; tbPower.AutoSize = false;
			tbPower.Size = new Size(190, 22); tbPower.BackColor = bar.BackColor; tbPower.SmallChange = 1; tbPower.LargeChange = 10;
			tbPower.ValueChanged += delegate { if (!powerSyncing) { core.TOverrideS = tbPower.Value; RefreshPower(); } };
			lblPower = new ToolStripLabel("Power override: 100%");
			ToolStripButton btnPower100 = new ToolStripButton("Reset power to 100%");
			btnPower100.DisplayStyle = ToolStripItemDisplayStyle.Text;
			btnPower100.Click += delegate { core.TOverrideS = 100; RefreshPower(); };

			// D-pad step
			ddStep = new ToolStripDropDownButton("D-pad step: 1 mm");
			ddStep.DisplayStyle = ToolStripItemDisplayStyle.Text;
			float[] steps = { 0.1f, 0.5f, 1f, 2f, 5f, 10f, 25f };
			foreach (float st in steps)
			{
				float v = st;
				ToolStripMenuItem si2 = new ToolStripMenuItem(v.ToString("0.#", CultureInfo.InvariantCulture) + " mm");
				si2.Click += delegate { SetDpadStep(v); };
				ddStep.DropDownItems.Add(si2);
			}
			SetDpadStep(dpadStep);

			// --- work area ---
			ToolStripDropDownButton ddCal = new ToolStripDropDownButton("Work area calibration");
			ddCal.DisplayStyle = ToolStripItemDisplayStyle.Text;
			ddCal.ToolTipText = "Record the four corner limits of the work area";
			ToolStripMenuItem calManual = new ToolStripMenuItem("Manual: set each corner...");
			calManual.Click += delegate { WorkAreaForm.Open(form, core, false); };
			ToolStripMenuItem calGuided = new ToolStripMenuItem("Guided: gamepad A / Enter...");
			calGuided.Click += delegate { WorkAreaForm.Open(form, core, true); };
			ddCal.DropDownItems.AddRange(new ToolStripItem[] { calManual, calGuided });
			ToolStripButton btnPlace = new ToolStripButton("Plate view");
			btnPlace.DisplayStyle = ToolStripItemDisplayStyle.Text;
			btnPlace.ToolTipText = "Switch between the plate view (place design / material) and the 2D view";
			btnPlace.Click += delegate { PlatePanel.Toggle(); };
			PlatePanel.StateChanged += delegate { btnPlace.Text = PlatePanel.IsOn ? "Switch to 2D view" : "Switch to plate view"; };
			btnPlace.Text = PlatePanel.IsOn ? "Switch to 2D view" : "Switch to plate view";
			ToolStripButton btnRecall = new ToolStripButton("Recall work area (head at bottom-left)");
			btnRecall.DisplayStyle = ToolStripItemDisplayStyle.Text;
			btnRecall.ToolTipText = "After a restart: move the head to the OUTER bottom-left corner, then press this. The saved size is rebuilt from that point and the origin is set the buffer distance inside it.";
			btnRecall.Click += delegate { RecallSavedArea(); };
			ToolStripButton btnSafe = new ToolStripButton("Set origin at safe bottom-left (+buffer)");
			btnSafe.DisplayStyle = ToolStripItemDisplayStyle.Text;
			btnSafe.ToolTipText = "Work origin goes at the calibrated bottom-left corner plus the safety buffer. The head does not move.";
			btnSafe.Click += delegate { SetOriginAtSafeCorner(); };
			ToolStripButton btnTrace = new ToolStripButton("Trace material outline (min power)");
			btnTrace.DisplayStyle = ToolStripItemDisplayStyle.Text;
			btnTrace.ToolTipText = "Moves the head around the work material outline with the laser at the low focus-beam power, so you can see where the material is.";
			btnTrace.Click += delegate { TraceMaterial(); };
			ToolStripButton btnOrigin = new ToolStripButton("Set work origin here");
			btnOrigin.DisplayStyle = ToolStripItemDisplayStyle.Text;
			btnOrigin.Click += delegate { if (core.CanDoZeroing) core.SetNewZero(); };
			lblArea = new ToolStripLabel();

			lblPad = new ToolStripLabel("Gamepad: looking...");
			ToolStripLabel lblPadHelp1 = new ToolStripLabel("A zero / next corner  Y set origin  B go to zero");
			ToolStripLabel lblPadHelp2 = new ToolStripLabel("X focus  LB/RB speed  LT precise  RT turbo");

			bar.Items.AddRange(new ToolStripItem[] {
				Heading("FOCUS BEAM POWER"), lblFocus,
				new ToolStripSeparator(),
				Heading("JOB POWER OVERRIDE"), lblPower, btnPower100,
				new ToolStripSeparator(),
				Heading("WORK AREA"), ddCal, btnSafe, btnOrigin, lblArea,
				new ToolStripSeparator(),
				Heading("GAMEPAD"), ddStep, lblPad, lblPadHelp1, lblPadHelp2
			});

			Control gb = FindControl(form, "GBCommands"), con = FindControl(form, "tableLayoutPanel6");
			if (gb != null && con != null) { consolePanel = con; con.Visible = false; gb.Controls.Add(bar); bar.BringToFront(); }
			else { bar.Dock = DockStyle.Bottom; bar.LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow; form.Controls.Add(bar); }
			UpdateFocusLabel();

			// --- focus safety ---
			focusOffTimer = new System.Windows.Forms.Timer();
			focusOffTimer.Interval = 1000;
			focusOffTimer.Tick += delegate { FocusTick(); };
			core.MachineStatusChanged += OnMachineStatus;
			form.FormClosing += delegate { if (focusOn) SetFocus(false, false); };

			// --- work area limits ---
			WorkArea.Changed += delegate { RefreshArea(); };
			core.OnFileLoading += delegate { WorkArea.Busy = true; };
			core.OnFileLoaded += delegate { WorkArea.Busy = false; RefreshArea(); };
			WorkArea.OriginRequested += delegate (PointF corner) { SetOriginAt(corner.X + WorkArea.Buffer, corner.Y + WorkArea.Buffer); };
			System.Windows.Forms.Timer areaTimer = new System.Windows.Forms.Timer();
			areaTimer.Interval = 1000;
			areaTimer.Tick += delegate { RefreshArea(); RefreshPower(); };
			core.OnOverrideChange += RefreshPower;
			core.OnProgramEnded += delegate
			{
				if (!returnToOrigin) return;
				try { core.EnqueueCommand(new GrblCommand("G0 X0 Y0")); } catch { }   // work origin is fixed: head always returns to it
			};
			areaTimer.Start();
			RefreshArea();

			// --- Features menu (everything added for the TTS-5S Pro) ---
			BuildFeaturesMenu(form, grblMenu);
			PlatePanel.Attach(form, core);
			WorkArea.Changed += delegate { WorkMaterial.Retie(); };   // the material follows the plate

			Gamepad.Start(form);
		}

		private static void BuildFeaturesMenu(Form form, ToolStripMenuItem grblMenu)
		{
			ToolStripMenuItem features = new ToolStripMenuItem("Features");

			ToolStripMenuItem miFocus = new ToolStripMenuItem("Focus laser ON");
			miFocus.Click += delegate { SetFocus(!focusOn, true); };
			ToolStripMenuItem miFocusPow = new ToolStripMenuItem("Focus power");
			int[] pows = { 5, 10, 20, 30, 50 };
			foreach (int v in pows)
			{
				int val = v;
				ToolStripMenuItem pi = new ToolStripMenuItem((val / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + " %");
				pi.Click += delegate { tbFocus.Value = val; };
				miFocusPow.DropDownItems.Add(pi);
			}

			ToolStripMenuItem miJob = new ToolStripMenuItem("Job power override: 100%");
			miJobRef = miJob;
			AddOv(miJob, "+10 %", HotKeysManager.HotKey.Actions.OverridePowerUp, 10);
			AddOv(miJob, "+1 %", HotKeysManager.HotKey.Actions.OverridePowerUp, 1);
			AddOv(miJob, "-1 %", HotKeysManager.HotKey.Actions.OverridePowerDown, 1);
			AddOv(miJob, "-10 %", HotKeysManager.HotKey.Actions.OverridePowerDown, 10);
			AddOv(miJob, "Reset to 100 %", HotKeysManager.HotKey.Actions.OverridePowerDefault, 1);

			ToolStripMenuItem miTimeout = new ToolStripMenuItem("Focus auto-off");
			string[] toNames = { "30 seconds", "1 minute", "5 minutes", "15 minutes", "Never" };
			int[] toMs = { 30000, 60000, 300000, 900000, 0 };
			for (int k = 0; k < toNames.Length; k++)
			{
				int tms = toMs[k];
				ToolStripMenuItem ti = new ToolStripMenuItem(toNames[k]);
				ti.Click += delegate { focusTimeoutMs = tms; try { Settings.SetObject(KeyFocusTimeout, tms); } catch { } if (focusOn) focusStart = DateTime.UtcNow; };
				miTimeout.DropDownItems.Add(ti);
			}
			miTimeout.DropDownOpening += delegate { foreach (ToolStripMenuItem t in miTimeout.DropDownItems) t.Checked = toMs[miTimeout.DropDownItems.IndexOf(t)] == focusTimeoutMs; };

			ToolStripMenuItem miReturn = new ToolStripMenuItem("Return to work origin after job");
			miReturn.CheckOnClick = true; miReturn.Checked = returnToOrigin;
			miReturn.Click += delegate { ReturnToOrigin = miReturn.Checked; };
			ReturnChanged += delegate { miReturn.Checked = returnToOrigin; };
			ToolStripMenuItem miText = new ToolStripMenuItem("Add text / choose font...");
			miText.Click += delegate { TextForm.Open(form, core); };
			ToolStripMenuItem miWsSave = new ToolStripMenuItem("Save workspace...");
			miWsSave.Click += delegate { PlatePanel.SaveWorkspace(); };
			ToolStripMenuItem miWsOpen = new ToolStripMenuItem("Open workspace...");
			miWsOpen.Click += delegate { PlatePanel.OpenWorkspace(); };
			ToolStripMenuItem miTrace = new ToolStripMenuItem("Trace material outline (min power)");
			miTrace.Click += delegate { TraceMaterial(); };

			ToolStripMenuItem miArea = new ToolStripMenuItem("Work area calibration");
			ToolStripMenuItem miManual = new ToolStripMenuItem("Manual: set each corner...");
			miManual.Click += delegate { WorkAreaForm.Open(form, core, false); };
			ToolStripMenuItem miGuided = new ToolStripMenuItem("Guided: gamepad A / Enter...");
			miGuided.Click += delegate { WorkAreaForm.Open(form, core, true); };
			miArea.DropDownItems.AddRange(new ToolStripItem[] { miManual, miGuided });
			ToolStripMenuItem miPlace = new ToolStripMenuItem("Plate view: place design / work material");
			miPlace.Click += delegate { PlatePanel.Toggle(); };
			PlatePanel.StateChanged += delegate { miPlace.Checked = PlatePanel.IsOn; };
			ToolStripMenuItem miRecall = new ToolStripMenuItem("Recall work area (head at bottom-left)");
			miRecall.Click += delegate { RecallSavedArea(); };
			ToolStripMenuItem miSafe = new ToolStripMenuItem("Set origin at safe bottom-left (+buffer)");
			miSafe.Click += delegate { SetOriginAtSafeCorner(); };
			ToolStripMenuItem miClear = new ToolStripMenuItem("Clear work area limits");
			miClear.Click += delegate { WorkArea.Clear(); };

			ToolStripMenuItem miSpeed = new ToolStripMenuItem("Gamepad max speed");
			for (int i = 0; i < SpeedTiers.Length; i++)
			{
				int idx = i;
				ToolStripMenuItem si = new ToolStripMenuItem(SpeedTiers[i] + " mm/min");
				si.Click += delegate { tier = idx; };
				miSpeed.DropDownItems.Add(si);
			}

			ToolStripMenuItem miStep = new ToolStripMenuItem("Gamepad D-pad step");
			foreach (float st in new float[] { 0.1f, 0.5f, 1f, 2f, 5f, 10f, 25f })
			{
				float v = st;
				ToolStripMenuItem si3 = new ToolStripMenuItem(v.ToString("0.#", CultureInfo.InvariantCulture) + " mm");
				si3.Click += delegate { SetDpadStep(v); };
				miStep.DropDownItems.Add(si3);
			}
			ToolStripMenuItem miDefaults = new ToolStripMenuItem("TTS-5S Pro defaults...");
			miDefaults.Click += delegate { ApplyDefaults(form); };

			features.DropDownOpening += delegate { miFocus.Checked = focusOn; };
			features.DropDownItems.AddRange(new ToolStripItem[] {
				miFocus, miFocusPow, miTimeout, new ToolStripSeparator(),
				miJob, miReturn, new ToolStripSeparator(),
				miWsOpen, miWsSave, new ToolStripSeparator(),
				miArea, miRecall, miSafe, miPlace, miText, miTrace, miClear, new ToolStripSeparator(),
				miSpeed, miStep, miDefaults
			});

			MenuStrip ms = grblMenu.Owner as MenuStrip;
			if (ms != null) ms.Items.Insert(ms.Items.IndexOf(grblMenu) + 1, features);
			else grblMenu.DropDownItems.Add(features);
		}

		// "Print plate" for the main preview: fills the bed (calibrated work area, or the table size) and outlines it.
		// Called from GrblPanel3D just before the grid is drawn; units are mm in work coordinates.
		internal static void DrawPlate(SharpGL.OpenGL gl, GrblCore c, float br, float bgc, float bb)
		{
			if (c == null || gl == null) return;     // the panel draws before the core is attached
			try
			{
				float x0, y0, x1, y1;
				if (WorkArea.Calibrated)
				{
					RectangleF r = WorkArea.LimitInWork(c.WorkingOffset);
					x0 = r.Left; y0 = r.Top; x1 = r.Right; y1 = r.Bottom;
				}
				else
				{
					if (GrblCore.Configuration == null) return;
					x0 = 0; y0 = 0; x1 = (float)GrblCore.Configuration.TableWidth; y1 = (float)GrblCore.Configuration.TableHeight;
				}
				if (x1 - x0 < 1 || y1 - y0 < 1) return;

				gl.Disable(SharpGL.OpenGL.GL_DEPTH_TEST);
				gl.Color(Math.Min(1f, br + 0.09f), Math.Min(1f, bgc + 0.10f), Math.Min(1f, bb + 0.12f), 1f);
				gl.Begin(SharpGL.OpenGL.GL_QUADS);
				gl.Vertex(x0, y0, -0.1f); gl.Vertex(x1, y0, -0.1f); gl.Vertex(x1, y1, -0.1f); gl.Vertex(x0, y1, -0.1f);
				gl.End();
				gl.LineWidth(2f);
				gl.Color(WorkArea.Calibrated ? 0.18f : 0.35f, WorkArea.Calibrated ? 0.75f : 0.55f, WorkArea.Calibrated ? 0.45f : 0.65f, 1f);
				gl.Begin(SharpGL.OpenGL.GL_LINE_LOOP);
				gl.Vertex(x0, y0, 0.05f); gl.Vertex(x1, y0, 0.05f); gl.Vertex(x1, y1, 0.05f); gl.Vertex(x0, y1, 0.05f);
				gl.End();
				if (WorkArea.Calibrated)
				{
					RectangleF o = WorkArea.OuterInWork(c.WorkingOffset);
					gl.LineWidth(1f);
					gl.Color(0.8f, 0.25f, 0.25f, 1f);
					gl.Begin(SharpGL.OpenGL.GL_LINE_LOOP);
					gl.Vertex(o.Left, o.Top, 0.04f); gl.Vertex(o.Right, o.Top, 0.04f); gl.Vertex(o.Right, o.Bottom, 0.04f); gl.Vertex(o.Left, o.Bottom, 0.04f);
					gl.End();
				}
				PointF[] mat = WorkMaterial.WorkPoints(c.WorkingOffset);
				if (mat.Length >= 2)
				{
					gl.LineWidth(2f);
					gl.Color(0.9f, 0.6f, 0.2f, 1f);
					gl.Begin(WorkMaterial.Closed ? SharpGL.OpenGL.GL_LINE_LOOP : SharpGL.OpenGL.GL_LINE_STRIP);
					foreach (PointF q in mat) gl.Vertex(q.X, q.Y, 0.06f);
					gl.End();
				}
				gl.Enable(SharpGL.OpenGL.GL_DEPTH_TEST);
			}
			catch { try { gl.Enable(SharpGL.OpenGL.GL_DEPTH_TEST); } catch { } }
		}

		// Puts the work origin at a machine position without moving the head: G92 declares the head's
		// current work coordinate as (head - origin), so work (0,0) lands exactly at (ox, oy) in machine coordinates.
		private static void SetOriginAt(float ox, float oy)
		{
			if (!core.CanDoZeroing) return;
			GPoint m = core.MachinePosition;
			string x = (m.X - ox).ToString("0.###", CultureInfo.InvariantCulture), y = (m.Y - oy).ToString("0.###", CultureInfo.InvariantCulture);
			core.EnqueueCommand(new GrblCommand("G92 X" + x + " Y" + y));
		}

		private static void SetOriginAtSafeCorner()
		{
			if (!WorkArea.Calibrated)
			{
				MessageBox.Show(mainForm, WorkArea.HasSaved
					? "The work area is not active in this session. Move the head to the OUTER bottom-left corner and press \"Recall work area\" instead."
					: "Calibrate the four corners first (Work area calibration).", "Safe origin");
				return;
			}
			SetOriginAt(WorkArea.UsableMinX, WorkArea.UsableMinY);
		}

		// After a restart: the head sits on the outer bottom-left corner; the saved size is rebuilt from there.
		// hands the machine panel to the workbench's sidebar
		internal static string PadStatus
		{
			get { return (lblPad != null ? lblPad.Text : "Gamepad: looking...") + "   |   D-pad step: " + dpadStep.ToString("0.#", CultureInfo.InvariantCulture) + " mm"; }
		}
		internal static bool PadConnected { get { return lblPad != null && lblPad.Text.StartsWith("Gamepad: connected"); } }
		internal static string PadShort
		{
			get
			{
				string t = lblPad != null ? lblPad.Text : "";
				if (PadConnected) return "Gamepad connected  \u00B7  " + t.Substring("Gamepad: connected".Length).Trim(' ', '\u00B7') + "  \u00B7  D-pad step " + dpadStep.ToString("0.#", CultureInfo.InvariantCulture) + " mm";
				if (t.Contains("not found")) return "Gamepad not found - press a button on it";
				return t.Length == 0 ? "Gamepad: looking..." : t;
			}
		}
		internal const string PadHelp = "Gamepad:  A zero / next corner   Y set origin   B go to zero   X focus   LB/RB speed   LT precise   RT turbo";

		private static readonly List<KeyValuePair<Label, ToolStripItem>> mirrors = new List<KeyValuePair<Label, ToolStripItem>>();
		private static TileButton mpFocus;
		private static readonly List<TileButton> stepChips = new List<TileButton>();

		private static void MHead(Panel p, ref int y, string text, string icon)
		{
			if (y > 8) y += 12;
			IconHeading h = new IconHeading(icon, text); h.Location = new Point(8, y); h.Size = new Size(300, 34); p.Controls.Add(h); y += 44;
		}
		private static TileButton MBtn(Panel p, ref int y, string icon, string text, int col, int cols, Action a, string kind)
		{
			int w = cols == 1 ? 300 : 146;
			TileButton b = new TileButton(); b.Compact = true; b.Icon = icon; b.Text = text; b.Kind = kind; b.Size = new Size(w, 44); b.Location = new Point(8 + col * 154, y);
			b.Click += delegate { try { a(); } catch { } };
			p.Controls.Add(b); if (col == cols - 1) y += 50; return b;
		}
		private static Label MMirror(Panel p, ref int y, ToolStripItem src, int h)
		{
			Label l = new Label(); l.Tag = "dim"; l.Location = new Point(8, y); l.Size = new Size(300, h); l.Text = src.Text;
			p.Controls.Add(l); mirrors.Add(new KeyValuePair<Label, ToolStripItem>(l, src)); y += h + 4; return l;
		}
		private static Label MText(Panel p, ref int y, string text, int h, bool dim)
		{
			Label l = new Label(); if (dim) l.Tag = "dim"; l.Location = new Point(8, y); l.Size = new Size(300, h); l.Text = text; p.Controls.Add(l); y += h + 4; return l;
		}

		// the Machine tab: big labelled buttons and sliders (replaces the old tool strip)
		internal static Control BuildMachinePanel()
		{
			if (bar == null) return null;
			if (bar.Parent != null) bar.Parent.Controls.Remove(bar);
			if (consolePanel != null) consolePanel.Visible = true;
			Panel p = new Panel(); p.Name = "roomy"; p.AutoScroll = true; p.Dock = DockStyle.Fill;
			bar.Visible = false; bar.Dock = DockStyle.None; p.Controls.Add(bar);   // kept (hidden) because the status code still writes to its labels
			int y = 8;

			MHead(p, ref y, "FOCUS BEAM", "focus");
			mpFocus = MBtn(p, ref y, "focus", "Focus beam", 0, 1, delegate { ToggleFocus(); }, "");
			MText(p, ref y, "Beam power", 22, false);
			tbFocus.Location = new Point(8, y); tbFocus.Size = new Size(300, 36); p.Controls.Add(tbFocus); y += 40;
			MMirror(p, ref y, lblFocus, 22);

			MHead(p, ref y, "JOB POWER", "sun");
			MText(p, ref y, "Scales the power of the running job.", 22, true);
			tbPower.Location = new Point(8, y); tbPower.Size = new Size(300, 36); p.Controls.Add(tbPower); y += 40;
			MMirror(p, ref y, lblPower, 22);
			MBtn(p, ref y, "rotate", "Reset to 100%", 0, 1, delegate { core.TOverrideS = 100; RefreshPower(); }, "");

			MHead(p, ref y, "WORK AREA", "grid");
			MMirror(p, ref y, lblArea, 44);
			MBtn(p, ref y, "grid", "Calibrate: type corners", 0, 2, delegate { WorkAreaForm.Open(mainForm, core, false); }, "");
			MBtn(p, ref y, "keyboard", "Calibrate: gamepad guided", 1, 2, delegate { WorkAreaForm.Open(mainForm, core, true); }, "");
			MBtn(p, ref y, "home", "Recall saved area", 0, 2, delegate { RecallSavedArea(); }, "");
			MBtn(p, ref y, "check", "Origin at safe corner", 1, 2, delegate { SetOriginAtSafeCorner(); }, "");
			MBtn(p, ref y, "plus", "Set work origin here", 0, 2, delegate { if (core.CanDoZeroing) core.SetNewZero(); }, "");
			MBtn(p, ref y, "trace", "Trace material edge", 1, 2, delegate { TraceMaterial(); }, "");

			MHead(p, ref y, "GAMEPAD", "keyboard");
			MText(p, ref y, "D-pad step (one tap moves this far, hold to keep moving)", 40, true);
			stepChips.Clear();
			float[] vals = { 0.1f, 0.5f, 1f, 2f, 5f, 10f, 25f };
			for (int i = 0; i < vals.Length; i++)
			{
				float v = vals[i];
				TileButton c = new TileButton(); c.Compact = false; c.Text = v.ToString("0.#", CultureInfo.InvariantCulture); c.Tag = v; c.Size = new Size(40, 40); c.Location = new Point(8 + i * 43, y);
				c.Click += delegate { SetDpadStep(v); };
				p.Controls.Add(c); stepChips.Add(c);
			}
			y += 46;
			MText(p, ref y, "Steps are in mm. The gamepad status and button guide are shown at the bottom left of the plate.", 60, true);

			System.Windows.Forms.Timer mt = new System.Windows.Forms.Timer(); mt.Interval = 400;
			mt.Tick += delegate { RefreshMachinePanel(); };
			mt.Start();
			return p;
		}

		private static void RefreshMachinePanel()
		{
			try
			{
				foreach (KeyValuePair<Label, ToolStripItem> m in mirrors)
				{
					if (m.Key.Text != m.Value.Text) m.Key.Text = m.Value.Text;
					Color fc = m.Value.ForeColor;
					m.Key.ForeColor = fc == Color.Red ? Theme.Danger : Theme.Dim;
				}
				if (mpFocus != null) mpFocus.Set("focus", focusOn ? btnFocus.Text : "Focus beam", focusOn ? "danger" : "", false);
				foreach (TileButton c in stepChips) { bool act = Math.Abs((float)c.Tag - dpadStep) < 0.001f; if (c.Active != act) { c.Active = act; c.Invalidate(); } }
			}
			catch { }
		}

		internal static ToolStrip ReleaseBar()
		{
			if (bar == null) return null;
			if (bar.Parent != null) bar.Parent.Controls.Remove(bar);
			if (consolePanel != null) consolePanel.Visible = true;
			bar.Dock = DockStyle.Fill; bar.Visible = true;
			return bar;
		}

		internal static void RecallSavedArea()
		{
			if (!WorkArea.HasSaved) { MessageBox.Show(mainForm, "Nothing saved yet. Calibrate the four corners once (Work area calibration) and it is remembered.", "Recall work area"); return; }
			if (!core.CanDoZeroing) { MessageBox.Show(mainForm, "Connect the laser and wait until it is idle first.", "Recall work area"); return; }
			string q = string.Format(CultureInfo.InvariantCulture,
				"Recall the saved work area ({0:0.#} x {1:0.#} mm, {2:0.#} mm buffer)?\r\n\r\nThe laser head must be on the OUTER bottom-left corner right now, the same corner you used when you calibrated. Everything is measured from where the head is.",
				WorkArea.SavedW, WorkArea.SavedH, WorkArea.Buffer);
			if (MessageBox.Show(mainForm, q, "Recall work area", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
			GPoint m = core.MachinePosition;
			WorkArea.RecallFrom(new PointF(m.X, m.Y));
			SetOriginAt(WorkArea.UsableMinX, WorkArea.UsableMinY);
		}

		private static ToolStripLabel Heading(string text)
		{
			ToolStripLabel l = new ToolStripLabel(text);
			l.Font = new Font(l.Font, FontStyle.Bold);
			return l;
		}

		private static Control FindControl(Control root, string name)
		{
			Control[] r = root.Controls.Find(name, true);
			return r.Length > 0 ? r[0] : null;
		}

		private static void AddOv(ToolStripDropDownItem parent, string text, HotKeysManager.HotKey.Actions action, int repeat)
		{
			ToolStripMenuItem mi = new ToolStripMenuItem(text);
			mi.Click += delegate { for (int i = 0; i < repeat; i++) core.HotKeyOverride(action); };
			parent.DropDownItems.Add(mi);
		}

		// ---------------------------------------------------------------- work area limits

		private static void RefreshArea()
		{
			if (mainForm == null || lblArea == null) return;
			if (mainForm.InvokeRequired) { try { mainForm.BeginInvoke(new Action(RefreshArea)); } catch { } return; }
			try
			{
				if (!WorkArea.Calibrated) { lblArea.Text = WorkArea.HasSaved ? string.Format(CultureInfo.InvariantCulture, "Saved {0:0} x {1:0} mm: not recalled", WorkArea.SavedW, WorkArea.SavedH) : "Not calibrated"; lblArea.ForeColor = SystemColors.GrayText; return; }
				LimitReport r = WorkArea.Check(core.LoadedFile, core.WorkingOffset);
				string size = string.Format(CultureInfo.InvariantCulture, "Active: {0:0.#} x {1:0.#} mm usable", WorkArea.Width, WorkArea.Height);
				if (r.HasJob && r.Out) { lblArea.Text = size + " - JOB OUTSIDE LIMITS"; lblArea.ForeColor = Color.Red; }
				else { lblArea.Text = size + (r.HasJob ? " - job fits" : ""); lblArea.ForeColor = bar.ForeColor; }
			}
			catch { }
		}

		// called by GrblCore.RunProgram: false = user chose not to start
		public static bool AllowRun(Form parent)
		{
			try
			{
				if (!WorkArea.Calibrated) return true;
				LimitReport r = WorkArea.Check(core.LoadedFile, core.WorkingOffset);
				if (!r.Out) return true;
				return MessageBox.Show(parent, r.Describe() + "\r\n\r\nRun anyway?", "Job outside calibrated work area",
					MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
			}
			catch { return true; }
		}

		private static ToolStripButton MakeOvButton(string text, HotKeysManager.HotKey.Actions action, int repeat)
		{
			ToolStripButton b = new ToolStripButton(text);
			b.DisplayStyle = ToolStripItemDisplayStyle.Text;
			b.Click += delegate { for (int i = 0; i < repeat; i++) core.HotKeyOverride(action); };
			return b;
		}

		// ---------------------------------------------------------------- focus beam

		private static int FocusS()
		{
			// slider is in tenths of a percent of the configured max S ($30)
			decimal max = GrblCore.Configuration != null ? GrblCore.Configuration.MaxPWM : 1000;
			return (int)Math.Max(1, Math.Round(tbFocus.Value * max / 1000m));
		}

		private static void UpdateFocusLabel()
		{
			lblFocus.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.0}% (S{1})", tbFocus.Value / 10.0, FocusS());
		}

		private static void SendFocusPower()
		{
			core.EnqueueCommand(new GrblCommand("M3 S" + FocusS().ToString(CultureInfo.InvariantCulture)));
		}

		internal static bool FocusIsOn { get { return focusOn; } }
		internal static void FocusOff() { if (focusOn) SetFocus(false, false); }
		internal static int JobSpeed { get { return core != null ? core.TOverrideG1 : 100; } set { if (core != null) core.TOverrideG1 = value; } }
		internal static int JobPower { get { return core != null ? core.TOverrideS : 100; } set { if (core != null) { core.TOverrideS = value; RefreshPower(); } } }

		internal static void ToggleFocus() { SetFocus(!focusOn, true); }

		private static void SetFocus(bool on, bool interactive)
		{
			if (on == focusOn) return;

			if (on)
			{
				if (!core.IsConnected || core.InProgram || core.MachineStatus != GrblCore.MacStatus.Idle)
				{
					if (interactive) MessageBox.Show("Connect the laser and wait until it is idle (no job running) to use the focus beam.", "Focus laser");
					return;
				}
				if (interactive && MessageBox.Show("The laser will turn ON and stay on until you switch it off. Laser eyewear on and hands clear?", "Focus laser", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
					return;

				core.EnqueueCommand(new GrblCommand("$32=0"));   // laser mode off so the beam may stay on while stationary
				SendFocusPower();
				focusOn = true;
				focusStart = DateTime.UtcNow; lastAssert = DateTime.UtcNow; focusOffTimer.Stop(); focusOffTimer.Start();
			}
			else
			{
				if (core.IsConnected)
				{
					core.EnqueueCommand(new GrblCommand("M5"));
					core.EnqueueCommand(new GrblCommand("$32=1"));  // restore laser mode
				}
				focusOn = false;
				focusOffTimer.Stop();
			}

			UpdateFocusButton();
		}

		private static void FocusTick()
		{
			if (!focusOn) return;
			bool outlining = WorkMaterial.Capturing;   // the beam never times out while you outline the material
			if (!outlining && focusTimeoutMs > 0 && (DateTime.UtcNow - focusStart).TotalMilliseconds >= focusTimeoutMs) { SetFocus(false, false); return; }
			// keep-alive: if the controller dropped the beam (jog cancel, reset of the output), switch it on again while the machine is idle
			if (core.IsConnected && core.MachineStatus == GrblCore.MacStatus.Idle && (DateTime.UtcNow - lastAssert).TotalMilliseconds > 2500)
			{ lastAssert = DateTime.UtcNow; SendFocusPower(); }
			UpdateFocusButton();
		}

		private static void UpdateFocusButton()
		{
			if (!focusOn) { RefreshFocusButton(); return; }
			string t = "■ Focus laser OFF";
			if (focusTimeoutMs > 0 && !WorkMaterial.Capturing)
			{
				int sec = (int)Math.Ceiling((focusTimeoutMs - (DateTime.UtcNow - focusStart).TotalMilliseconds) / 1000.0);
				if (sec < 0) sec = 0;
				t += string.Format(CultureInfo.InvariantCulture, " ({0}:{1:00})", sec / 60, sec % 60);
			}
			btnFocus.Text = t;
			btnFocus.BackColor = Color.Firebrick;
		}

		// shows the live job power override ("100%" = as programmed) and keeps the slider in step with it
		private static void RefreshPower()
		{
			if (mainForm == null || lblPower == null) return;
			if (mainForm.InvokeRequired) { try { mainForm.BeginInvoke(new Action(RefreshPower)); } catch { } return; }
			try
			{
				int cur = core.OverrideS, tar = core.TOverrideS;
				string t = "Power override: " + cur + "%" + (tar != cur ? " (to " + tar + "%)" : "");
				if (lblPower.Text != t) lblPower.Text = t;
				if (miJobRef != null && miJobRef.Text != "Job power override: " + cur + "%") miJobRef.Text = "Job power override: " + cur + "%";
				int v = Math.Max(tbPower.Minimum, Math.Min(tbPower.Maximum, tar));
				if (tbPower.Value != v && !tbPower.Focused) { powerSyncing = true; tbPower.Value = v; powerSyncing = false; }
			}
			catch { }
		}

		private static void SetDpadStep(float mm)
		{
			dpadStep = mm;
			try { Settings.SetObject("TTS5S.DPadStep", mm); } catch { }
			if (ddStep != null) ddStep.Text = "D-pad step: " + mm.ToString("0.#", CultureInfo.InvariantCulture) + " mm";
		}

		// laser on at the low focus power (used while outlining the material); the user is asked before it turns on
		internal static void SetBeam(bool on) { SetFocus(on, on); }

		// Walks the head around the work material outline with the beam at the (low) focus-beam power.
		// Everything is sent in MACHINE coordinates (G53), so a stale or changed work offset can never send the head somewhere else.
		internal static void TraceMaterial()
		{
			if (!WorkMaterial.Has) { MessageBox.Show(mainForm, "Set the work material first (Rectangle or Outline in the plate view).", "Trace outline"); return; }
			if (!core.IsConnected || core.InProgram || core.MachineStatus != GrblCore.MacStatus.Idle)
			{ MessageBox.Show(mainForm, "Connect the laser and wait until it is idle (no job running) to trace the outline.", "Trace outline"); return; }
			PointF[] p = WorkMaterial.MachinePoints();
			if (p.Length < 3) return;
			if (!WorkArea.Calibrated)
			{ MessageBox.Show(mainForm, "Calibrate or recall the work area first, so the outline can be checked against the limits before the head moves.", "Trace outline"); return; }
			foreach (PointF q in p)
				if (q.X < WorkArea.UsableMinX - 0.5f || q.X > WorkArea.UsableMaxX + 0.5f || q.Y < WorkArea.UsableMinY - 0.5f || q.Y > WorkArea.UsableMaxY + 0.5f)
				{ MessageBox.Show(mainForm, "The material outline goes past the usable work area, so it was not traced.", "Trace outline"); return; }
			if (focusOn) SetFocus(false, false);
			int s = FocusS();
			string q2 = string.Format(CultureInfo.InvariantCulture, "The head will trace the material outline ({0} points) with the laser ON at {1:0.0}% power (the focus-beam power), then go back to where it is now. Laser eyewear on and hands clear?", p.Length, tbFocus.Value / 10.0);
			if (MessageBox.Show(mainForm, q2, "Trace outline", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

			GPoint start = core.MachinePosition;
			Func<float, float, string> xy = delegate (float x, float y) { return "X" + x.ToString("0.###", CultureInfo.InvariantCulture) + " Y" + y.ToString("0.###", CultureInfo.InvariantCulture); };
			core.EnqueueCommand(new GrblCommand("M5"));
			core.EnqueueCommand(new GrblCommand("G53 G0 " + xy(p[0].X, p[0].Y)));
			core.EnqueueCommand(new GrblCommand("M3 S" + s.ToString(CultureInfo.InvariantCulture)));
			for (int i = 1; i < p.Length; i++)
				core.EnqueueCommand(new GrblCommand("G53 G1 " + xy(p[i].X, p[i].Y) + (i == 1 ? " F1500" : "")));
			core.EnqueueCommand(new GrblCommand("G53 G1 " + xy(p[0].X, p[0].Y)));
			core.EnqueueCommand(new GrblCommand("M5"));
			core.EnqueueCommand(new GrblCommand("G53 G0 " + xy(start.X, start.Y)));
		}

		private static void OnMachineStatus()
		{
			// if the connection drops while the beam is on, forget the state (the controller resets its outputs)
			if (focusOn && !core.IsConnected)
			{
				focusOn = false;
				focusOffTimer.Stop();
				if (bar.InvokeRequired) bar.BeginInvoke(new MethodInvoker(RefreshFocusButton)); else RefreshFocusButton();
			}
		}

		private static void RefreshFocusButton()
		{
			btnFocus.Text = "● Focus laser ON";
			btnFocus.BackColor = Color.Transparent;
		}

		// ---------------------------------------------------------------- defaults

		private static void ApplyDefaults(Form owner)
		{
			string msg = "Apply Two Trees TTS-5S Pro defaults?\r\n\r\n" +
				"Import defaults (saved in LaserGRBL): vector speed 800 mm/min, power 80 to 800.\r\n\r\n" +
				"Machine settings sent to the controller (only if connected and idle): $30=1000, $31=0, $32=1 (laser mode), $130=300, $131=300 (300 x 300 mm).";
			if (MessageBox.Show(owner, msg, "TTS-5S Pro defaults", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
				return;

			Settings.SetObject("GrayScaleConversion.VectorizeOptions.BorderSpeed", 800);
			Settings.SetObject("GrayScaleConversion.Gcode.LaserOptions.PowerMin", 80);
			Settings.SetObject("GrayScaleConversion.Gcode.LaserOptions.PowerMax", 800);

			if (core.IsConnected && !core.InProgram && core.MachineStatus == GrblCore.MacStatus.Idle)
			{
				string[] cmds = { "$30=1000", "$31=0", "$32=1", "$130=300", "$131=300" };
				foreach (string s in cmds) core.EnqueueCommand(new GrblCommand(s));
				MessageBox.Show(owner, "Done. Import defaults saved and machine settings sent.", "TTS-5S Pro defaults");
			}
			else
				MessageBox.Show(owner, "Import defaults saved. Connect the laser (idle) and run this again to send the machine settings.", "TTS-5S Pro defaults");
		}

		// ---------------------------------------------------------------- gamepad (XInput, Xbox-style controllers)

		private static class Gamepad
		{
			[StructLayout(LayoutKind.Sequential)]
			private struct XGamepad { public ushort Buttons; public byte LT; public byte RT; public short LX; public short LY; public short RX; public short RY; }
			[StructLayout(LayoutKind.Sequential)]
			private struct XState { public uint Packet; public XGamepad Pad; }

			[DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
			private static extern uint GetState14(uint index, out XState state);
			[DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
			private static extern uint GetState910(uint index, out XState state);

			private const ushort DUp = 0x0001, DDown = 0x0002, DLeft = 0x0004, DRight = 0x0008;
			private const ushort LB = 0x0100, RB = 0x0200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
			private const float Deadzone = 0.25f;
			private const int JogIntervalMs = 100;

			private static System.Windows.Forms.Timer timer;
			private static int api = 0;                  // 0 = unknown, 1 = xinput1_4, 2 = xinput9_1_0, -1 = none
			private static ushort prevButtons;
			private static bool jogging;
			private static bool wasConnected;
			private static bool lastContinuousSet;
			private static GrblCore.JogDirection lastDir;
			private static int lastSpeedBucket;
			private static int lastJogTick;
			private static int padHeldSince;
			private static GrblCore.JogDirection lastPadDir;

			public static void Start(Form form)
			{
				timer = new System.Windows.Forms.Timer();
				timer.Interval = 40;
				timer.Tick += Poll;
				timer.Start();
				form.FormClosed += delegate { timer.Stop(); };
			}

			private static bool TryRead(out XState state)
			{
				state = new XState();
				if (api == -1) return false;
				for (uint i = 0; i < 4; i++)
				{
					uint rc;
					try
					{
						if (api == 2) rc = GetState910(i, out state);
						else
						{
							try { rc = GetState14(i, out state); api = 1; }
							catch (DllNotFoundException) { api = 2; rc = GetState910(i, out state); }
						}
					}
					catch (DllNotFoundException) { api = -1; return false; }
					catch (EntryPointNotFoundException) { api = -1; return false; }
					if (rc == 0) return true;   // ERROR_SUCCESS
				}
				return false;
			}

			private static void SetLabel()
			{
				if (lblPad == null) return;
				if (api == -1) lblPad.Text = "Gamepad: XInput not available";
				else if (!wasConnected) lblPad.Text = "Gamepad: not found (press a button)";
				else lblPad.Text = "Gamepad: connected · " + TierNames[Math.Min(tier, TierNames.Length - 1)] + " " + SpeedTiers[tier] + " mm/min";
			}

			private static void Poll(object sender, EventArgs e)
			{
				XState st;
				bool ok = TryRead(out st);
				if (ok != wasConnected) { wasConnected = ok; SetLabel(); }
				if (!ok) { StopJog(); prevButtons = 0; return; }

				ushort buttons = st.Pad.Buttons;
				ushort pressed = (ushort)(buttons & ~prevButtons);
				prevButtons = buttons;

				// speed tier
				if ((pressed & LB) != 0 && tier > 0) { tier--; SetLabel(); }
				if ((pressed & RB) != 0 && tier < SpeedTiers.Length - 1) { tier++; SetLabel(); }

				// work-material outline capture: A adds a point, X undoes, Y finishes, B cancels
				if (WorkMaterial.Capturing)
				{
					GPoint mp = core.MachinePosition;
					if ((pressed & A) != 0) WorkMaterial.Add(new PointF(mp.X, mp.Y));
					if ((pressed & X) != 0) WorkMaterial.Undo();
					if ((pressed & Y) != 0) WorkMaterial.Finish();
					if ((pressed & B) != 0) WorkMaterial.Cancel();
					pressed = (ushort)(pressed & ~(A | B | X | Y));
				}

				// Y: set the work origin here, independent of anything else
				if ((pressed & Y) != 0 && !core.InProgram && core.CanDoZeroing) core.SetNewZero();

				// guided work-area capture: A stores the corner, B cancels
				if (WorkArea.CaptureActive)
				{
					if ((pressed & A) != 0) { GPoint m = core.MachinePosition; WorkArea.CaptureStore(new PointF(m.X, m.Y)); }
					if ((pressed & B) != 0) WorkArea.CancelCapture();
					pressed = (ushort)(pressed & ~(A | B | X));
				}

				// action buttons (never while a job is running)
				if (!core.InProgram)
				{
					if ((pressed & A) != 0 && core.CanDoZeroing) core.SetNewZero();
					if ((pressed & B) != 0 && core.JogEnabled) core.EnqueueCommand(new GrblCommand("$J=G90X0Y0F3000"));
					if ((pressed & X) != 0) LaserExtras.ToggleFocus();
				}

				if (!core.JogEnabled) { StopJog(); return; }

				// ---- movement: D-pad, left stick (proportional) and right stick (precise); all follow the speed tier
				float lx = st.Pad.LX / 32767f, ly = st.Pad.LY / 32767f, rx = st.Pad.RX / 32767f, ry = st.Pad.RY / 32767f;
				float lmag = (float)Math.Sqrt(lx * lx + ly * ly), rmag = (float)Math.Sqrt(rx * rx + ry * ry);
				int hx = ((buttons & DRight) != 0 ? 1 : 0) - ((buttons & DLeft) != 0 ? 1 : 0);
				int hy = ((buttons & DUp) != 0 ? 1 : 0) - ((buttons & DDown) != 0 ? 1 : 0);

				// speed: LB/RB pick the tier, LT = precise (a quarter of it), RT = turbo (the fastest tier)
				float baseSpeed = SpeedTiers[tier];
				if (st.Pad.RT > 100) baseSpeed = SpeedTiers[SpeedTiers.Length - 1];
				if (st.Pad.LT > 100) baseSpeed *= 0.25f;

				GrblCore.JogDirection dir = GrblCore.JogDirection.N;
				float speed = 0; bool move = false, fromPad = false;
				if (hx != 0 || hy != 0) { dir = PadDirection(hx, hy); speed = Math.Max(30f, baseSpeed); move = true; fromPad = true; }
				else if (lmag > Deadzone)
				{
					float sc = Math.Min(1f, (lmag - Deadzone) / (1f - Deadzone));
					speed = Math.Max(30f, baseSpeed * sc * sc); dir = DirectionFromStick(lx, ly); move = true;
				}
				else if (rmag > Deadzone)
				{
					float sc = Math.Min(1f, (rmag - Deadzone) / (1f - Deadzone));   // right stick: fine control, a quarter of the speed
					speed = Math.Max(20f, baseSpeed * 0.25f * sc * sc); dir = DirectionFromStick(rx, ry); move = true;
				}

				if (!move) { padHeldSince = 0; StopJog(); return; }

				bool continuous = core.ContinuosJogEnabled;
				if (fromPad && !continuous)
				{
					// D-pad: a tap moves one step, holding it keeps the head moving at the chosen speed
					int t0 = Environment.TickCount;
					if (padHeldSince == 0 || dir != lastPadDir)
					{
						padHeldSince = t0; lastPadDir = dir; lastJogTick = t0;
						core.JogToDirection(dir, 3000f, (decimal)dpadStep);
						return;
					}
					if (t0 - padHeldSince < 400) return;   // still just a tap
				}
				if (!fromPad) padHeldSince = 0;
				bool diagonal = dir == GrblCore.JogDirection.NE || dir == GrblCore.JogDirection.NW || dir == GrblCore.JogDirection.SE || dir == GrblCore.JogDirection.SW;

				if (continuous)
				{
					// continuous jog re-targets the whole move, so only send when the request really changes
					int bucket = (int)(speed / 100f);
					if (!lastContinuousSet || dir != lastDir || bucket != lastSpeedBucket)
					{
						core.ContinuousJogToDirection(dir, speed);
						lastDir = dir; lastSpeedBucket = bucket; lastContinuousSet = true;
					}
					jogging = true;
					return;
				}

				int now = Environment.TickCount;
				if (now - lastJogTick < JogIntervalMs) return;
				int dt = jogging ? Math.Min(now - lastJogTick, 250) : JogIntervalMs;
				lastJogTick = now;

				// distance the head covers in one interval at this speed (diagonals add the step to both axes)
				double mm = speed / 60.0 * dt / 1000.0 * 1.1;
				if (diagonal) mm /= Math.Sqrt(2);
				mm = Math.Max(0.02, Math.Round(mm, 2));
				core.JogToDirection(dir, speed, (decimal)mm);
				jogging = true;
			}

			private static GrblCore.JogDirection PadDirection(int hx, int hy)
			{
				if (hx > 0) return hy > 0 ? GrblCore.JogDirection.NE : (hy < 0 ? GrblCore.JogDirection.SE : GrblCore.JogDirection.E);
				if (hx < 0) return hy > 0 ? GrblCore.JogDirection.NW : (hy < 0 ? GrblCore.JogDirection.SW : GrblCore.JogDirection.W);
				return hy > 0 ? GrblCore.JogDirection.N : GrblCore.JogDirection.S;
			}

			private static void StopJog()
			{
				if (!jogging) return;
				jogging = false;
				lastContinuousSet = false;
				if (core.ContinuosJogEnabled) core.ContinuousJogAbort();
				else core.SendImmediate(0x85, true);   // GRBL jog cancel: stops the head right away
			}

			private static GrblCore.JogDirection DirectionFromStick(float x, float y)
			{
				double angle = Math.Atan2(y, x) * 180.0 / Math.PI;   // 0 = right, 90 = up
				if (angle < 0) angle += 360.0;
				int sector = (int)Math.Round(angle / 45.0) % 8;
				switch (sector)
				{
					case 0: return GrblCore.JogDirection.E;
					case 1: return GrblCore.JogDirection.NE;
					case 2: return GrblCore.JogDirection.N;
					case 3: return GrblCore.JogDirection.NW;
					case 4: return GrblCore.JogDirection.W;
					case 5: return GrblCore.JogDirection.SW;
					case 6: return GrblCore.JogDirection.S;
					default: return GrblCore.JogDirection.SE;
				}
			}
		}
	}
}
