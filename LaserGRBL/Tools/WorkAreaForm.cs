// Two Trees TTS-5S Pro additions for LaserGRBL (GPLv3, same as LaserGRBL).
// Code-only dialog: record the four corner limits by jogging the head there, then
// preview/simulate the loaded job against them.

using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace LaserGRBL
{
	internal class WorkAreaForm : Form
	{
		private readonly GrblCore core;
		private readonly Panel canvas;
		private readonly Label lblLive, lblResult;
		private Label lblGuide;
		private readonly Label[] lblCorner = new Label[4];
		private readonly Timer tick = new Timer();
		private LimitReport report;

		private static WorkAreaForm instance;

		// modeless on purpose: you can keep jogging from the main window or the gamepad while it is open
		public static void Open(Form parent, GrblCore core, bool startGuided)
		{
			if (instance == null || instance.IsDisposed)
			{
				instance = new WorkAreaForm(core);
				instance.Show(parent);
			}
			else instance.Activate();
			if (startGuided) WorkArea.StartCapture();
		}

		private WorkAreaForm(GrblCore c)
		{
			core = c;
			Text = "Work area calibration";
			FormBorderStyle = FormBorderStyle.Sizable;
			MaximizeBox = true; MinimizeBox = false;
			StartPosition = FormStartPosition.CenterScreen;
			AutoScroll = true; AutoScrollMinSize = new Size(760, 640);   // never cut off: small or scaled screens get scroll bars
			Rectangle wa = Screen.PrimaryScreen.WorkingArea;
			ClientSize = new Size(Math.Min(760, wa.Width - 40), Math.Min(640, wa.Height - 90));
			KeyPreview = true;
			BackColor = ColorScheme.FormBackColor;
			ForeColor = ColorScheme.FormForeColor;

			canvas = new DoubleBufferedPanel();
			canvas.Location = new Point(10, 10);
			canvas.Size = new Size(430, 620);
			canvas.BackColor = Color.White;
			canvas.BorderStyle = BorderStyle.FixedSingle;
			canvas.Paint += PaintCanvas;
			Controls.Add(canvas);

			Label help = new Label();
			help.Location = new Point(450, 10); help.Size = new Size(300, 62);
			help.Text = "Jog the laser head (jog pad or gamepad) to each outer corner of the area you want to allow, then press that corner's button. Limits are machine coordinates and last until the laser is power-cycled.";
			Controls.Add(help);

			lblLive = new Label();
			lblLive.Location = new Point(450, 76); lblLive.Size = new Size(300, 20);
			Controls.Add(lblLive);

			Button guided = MakeButton("Guided capture (gamepad A / Enter)", 450, 100, 300);
			guided.Click += delegate { WorkArea.StartCapture(); };
			lblGuide = new Label();
			lblGuide.Location = new Point(450, 132); lblGuide.Size = new Size(300, 34);
			lblGuide.Font = new Font(Font, FontStyle.Bold);
			Controls.Add(lblGuide);

			CheckBox cbOrigin = new CheckBox();
			cbOrigin.Text = "Bottom-left corner also sets the work origin";
			cbOrigin.Location = new Point(450, 168); cbOrigin.Size = new Size(300, 22);
			cbOrigin.Checked = WorkArea.AutoOrigin;
			cbOrigin.CheckedChanged += delegate { WorkArea.AutoOrigin = cbOrigin.Checked; };
			Controls.Add(cbOrigin);

			Label lblBuf = new Label(); lblBuf.Text = "Safety buffer (mm)"; lblBuf.Location = new Point(450, 196); lblBuf.Size = new Size(130, 20);
			Controls.Add(lblBuf);
			NumericUpDown nBuf = new NumericUpDown();
			nBuf.DecimalPlaces = 1; nBuf.Minimum = 0; nBuf.Maximum = 50; nBuf.Value = (decimal)WorkArea.Buffer;
			nBuf.Location = new Point(590, 193); nBuf.Size = new Size(70, 22);
			nBuf.ValueChanged += delegate { WorkArea.SetBuffer((float)nBuf.Value); };
			Controls.Add(nBuf);

			int y = 222;
			for (int i = 0; i < 4; i++)
			{
				int idx = i;
				Button b = new Button();
				b.Text = "Set " + WorkArea.Names[i].ToLowerInvariant();
				b.Location = new Point(450, y); b.Size = new Size(140, 28);
				b.FlatStyle = FlatStyle.System;
				b.Click += delegate { Record(idx); };
				Controls.Add(b);
				lblCorner[i] = new Label();
				lblCorner[i].Location = new Point(596, y + 6); lblCorner[i].Size = new Size(160, 20);
				Controls.Add(lblCorner[i]);
				y += 34;
			}

			Button clear = MakeButton("Clear limits", 450, y + 6, 140);
			clear.Click += delegate { WorkArea.Clear(); Refresh2(); };
			Button write = MakeButton("Write size to $130/$131", 596, y + 6, 156);
			write.Click += WriteSize;
			Button origin = MakeButton("Set work origin here", 450, y + 40, 140);
			origin.Click += delegate { core.SetNewZero(); };
			Button sim = MakeButton("Simulate loaded job", 596, y + 40, 156);
			sim.Click += delegate { Refresh2(); MessageBox.Show(this, report.Describe(), "Simulation", MessageBoxButtons.OK, report.Out ? MessageBoxIcon.Warning : MessageBoxIcon.Information); };

			lblResult = new Label();
			lblResult.Location = new Point(450, y + 80); lblResult.Size = new Size(300, 160);
			Controls.Add(lblResult);

			Button close = MakeButton("Close", 650, 604, 100);
			close.Click += delegate { Close(); };
			CancelButton = close;

			tick.Interval = 150;
			tick.Tick += delegate { UpdateLive(); canvas.Invalidate(); };
			tick.Start();
			EventHandler onCap = delegate { Refresh2(); };
			WorkArea.CaptureChanged += onCap;
			KeyDown += delegate (object s, KeyEventArgs e)
			{
				if (WorkArea.CaptureActive && e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; GPoint m = core.MachinePosition; WorkArea.CaptureStore(new PointF(m.X, m.Y)); }
			};
			FormClosed += delegate { tick.Stop(); tick.Dispose(); WorkArea.CaptureChanged -= onCap; WorkArea.CancelCapture(); };
			Refresh2();
		}

		private Button MakeButton(string text, int x, int y, int w)
		{
			Button b = new Button();
			b.Text = text; b.Location = new Point(x, y); b.Size = new Size(w, 28);
			b.FlatStyle = FlatStyle.System;
			Controls.Add(b);
			return b;
		}

		private void Record(int i)
		{
			GPoint m = core.MachinePosition;
			WorkArea.Record(i, new PointF(m.X, m.Y));
			Refresh2();
		}

		private void WriteSize(object s, EventArgs e)
		{
			if (!WorkArea.Calibrated) { MessageBox.Show(this, "Set all four corners first.", "Work area"); return; }
			if (core.MachineStatus != GrblCore.MacStatus.Idle) { MessageBox.Show(this, "The machine must be connected and idle.", "Work area"); return; }
			string w = Math.Round(WorkArea.OuterWidth, 1).ToString(CultureInfo.InvariantCulture);
			string h = Math.Round(WorkArea.OuterHeight, 1).ToString(CultureInfo.InvariantCulture);
			if (MessageBox.Show(this, "Send $130=" + w + " and $131=" + h + " to the controller?\r\n(The usable size inside the safety buffer, used for the table size in LaserGRBL.)", "Work area", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
			core.EnqueueCommand(new GrblCommand("$130=" + w));
			core.EnqueueCommand(new GrblCommand("$131=" + h));
		}

		private void UpdateLive()
		{
			GPoint m = core.MachinePosition, w = core.WorkPosition;
			lblLive.Text = string.Format(CultureInfo.InvariantCulture, "Head: machine X{0:0.0} Y{1:0.0}   work X{2:0.0} Y{3:0.0}", m.X, m.Y, w.X, w.Y);
		}

		private void Refresh2()
		{
			for (int i = 0; i < 4; i++)
				lblCorner[i].Text = WorkArea.Have[i] ? string.Format(CultureInfo.InvariantCulture, "X{0:0.0}  Y{1:0.0}", WorkArea.Corner[i].X, WorkArea.Corner[i].Y) : "not set";
			report = WorkArea.Check(core.LoadedFile, core.WorkingOffset);
			string head = WorkArea.Calibrated ? string.Format(CultureInfo.InvariantCulture, "Outer limits {0:0.0} x {1:0.0} mm; usable {2:0.0} x {3:0.0} mm after the {4:0.#} mm buffer.\r\n", WorkArea.OuterWidth, WorkArea.OuterHeight, WorkArea.Width, WorkArea.Height, WorkArea.Buffer) : "Set all four corners to enable limit checks.\r\n";
			lblResult.Text = head + report.Describe() + "\r\n\r\nTip: once all four corners are set, press \"Write size to $130/$131\". The laser then remembers the size, and Recall area can bring it back after a restart.";
			lblResult.ForeColor = report.Out ? Color.Firebrick : ForeColor;
			lblGuide.Text = WorkArea.CapturePrompt;
			lblGuide.ForeColor = WorkArea.CaptureActive ? Color.DarkOrange : ForeColor;
			UpdateLive(); canvas.Invalidate();
		}

		// canvas in MACHINE coordinates: limits (green), job (blue / red where outside), head (cross), work origin
		private void PaintCanvas(object s, PaintEventArgs e)
		{
			Graphics g = e.Graphics;
			g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
			GPoint wco = core.WorkingOffset, head = core.MachinePosition;
			float minX = Math.Min(0, head.X), maxX = Math.Max(0, head.X), minY = Math.Min(0, head.Y), maxY = Math.Max(0, head.Y);
			Grow(ref minX, ref maxX, ref minY, ref maxY, wco.X, wco.Y);
			if (WorkArea.Calibrated) { Grow(ref minX, ref maxX, ref minY, ref maxY, WorkArea.MinX, WorkArea.MinY); Grow(ref minX, ref maxX, ref minY, ref maxY, WorkArea.MaxX, WorkArea.MaxY); }
			else
			{
				for (int i = 0; i < 4; i++) if (WorkArea.Have[i]) Grow(ref minX, ref maxX, ref minY, ref maxY, WorkArea.Corner[i].X, WorkArea.Corner[i].Y);
			}
			if (report != null && report.Moves > 0)
			{
				Grow(ref minX, ref maxX, ref minY, ref maxY, report.Job.Left + wco.X, report.Job.Top + wco.Y);
				Grow(ref minX, ref maxX, ref minY, ref maxY, report.Job.Right + wco.X, report.Job.Bottom + wco.Y);
			}
			float pad = 10;
			float rangeX = Math.Max(maxX - minX, 50) + 2 * pad, rangeY = Math.Max(maxY - minY, 50) + 2 * pad;
			float sc = Math.Min((canvas.ClientSize.Width - 8) / rangeX, (canvas.ClientSize.Height - 8) / rangeY);
			Func<float, float, PointF> P = (mx, my) => new PointF(4 + (mx - minX + pad) * sc, canvas.ClientSize.Height - 4 - (my - minY + pad) * sc);

			if (WorkArea.Calibrated)
			{
				// outer limits you recorded (dashed) and the usable area inside the safety buffer (green)
				PointF oa = P(WorkArea.MinX, WorkArea.MaxY), ob = P(WorkArea.MaxX, WorkArea.MinY);
				using (Pen pn = new Pen(Color.Gray) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash }) g.DrawRectangle(pn, oa.X, oa.Y, ob.X - oa.X, ob.Y - oa.Y);
				PointF a = P(WorkArea.UsableMinX, WorkArea.UsableMaxY), b = P(WorkArea.UsableMaxX, WorkArea.UsableMinY);
				using (Brush br = new SolidBrush(Color.FromArgb(40, Color.SeaGreen))) g.FillRectangle(br, a.X, a.Y, b.X - a.X, b.Y - a.Y);
				using (Pen pn = new Pen(Color.SeaGreen, 2)) g.DrawRectangle(pn, a.X, a.Y, b.X - a.X, b.Y - a.Y);
			}
			else
			{
				using (Pen pn = new Pen(Color.Gray) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
					for (int i = 0; i < 4; i++)
					{
						if (!WorkArea.Have[i]) continue;
						PointF p = P(WorkArea.Corner[i].X, WorkArea.Corner[i].Y);
						g.DrawEllipse(pn, p.X - 4, p.Y - 4, 8, 8);
					}
			}

			// work origin
			PointF o = P(wco.X, wco.Y);
			using (Pen pn = new Pen(Color.DimGray)) { g.DrawLine(pn, o.X - 6, o.Y, o.X + 6, o.Y); g.DrawLine(pn, o.X, o.Y - 6, o.X, o.Y + 6); }
			g.DrawString("work 0,0", Font, Brushes.DimGray, o.X + 6, o.Y + 2);

			// simulated job
			if (report != null && report.Path.Count > 1)
			{
				using (Pen ok = new Pen(Color.RoyalBlue, 1)) using (Pen bad = new Pen(Color.Red, 1.5f))
					for (int i = 1; i < report.Path.Count; i++)
					{
						PointF p1 = P(report.Path[i - 1].X + wco.X, report.Path[i - 1].Y + wco.Y), p2 = P(report.Path[i].X + wco.X, report.Path[i].Y + wco.Y);
						g.DrawLine(report.PathOut[i] ? bad : ok, p1, p2);
					}
			}
			else if (report != null && report.Moves > 0)
			{
				PointF a = P(report.Job.Left + wco.X, report.Job.Bottom + wco.Y), b = P(report.Job.Right + wco.X, report.Job.Top + wco.Y);
				using (Pen pn = new Pen(Color.RoyalBlue)) g.DrawRectangle(pn, a.X, a.Y, b.X - a.X, b.Y - a.Y);
			}

			// live head
			PointF h = P(head.X, head.Y);
			using (Pen pn = new Pen(Color.OrangeRed, 2)) { g.DrawLine(pn, h.X - 8, h.Y, h.X + 8, h.Y); g.DrawLine(pn, h.X, h.Y - 8, h.X, h.Y + 8); }
		}

		private static void Grow(ref float minX, ref float maxX, ref float minY, ref float maxY, float x, float y)
		{
			if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y;
		}

		private class DoubleBufferedPanel : Panel
		{
			public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; }
		}
	}
}
