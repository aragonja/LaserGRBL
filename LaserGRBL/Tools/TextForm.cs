// Two Trees TTS-5S Pro additions for LaserGRBL (GPLv3, same as LaserGRBL).
// Type your own text, pick any installed font, and load it as a job (outline, optionally filled with lines).
// The text is created with its bottom-left corner at the work origin; use the plate view to move or resize it.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace LaserGRBL
{
	internal class TextForm : Form
	{
		public static void Open(Form owner, GrblCore core)
		{
			if (!core.CanLoadNewFile) { MessageBox.Show(owner, "Wait until the current job or load has finished.", "Add text"); return; }
			using (TextForm f = new TextForm(core)) f.ShowDialog(owner);
		}

		private readonly GrblCore core;
		private TextBox tbText;
		private ComboBox cbFont;
		private CheckBox cbBold, cbItalic, cbFill;
		private NumericUpDown nHeight, nSpacing, nSpeed, nPower;
		private Panel preview;

		private TextForm(GrblCore c)
		{
			core = c;
			Text = "Add text"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent;
			MaximizeBox = MinimizeBox = false; ClientSize = new Size(520, 470);
			BackColor = ColorScheme.FormBackColor; ForeColor = ColorScheme.FormForeColor;

			Label l1 = new Label(); l1.Text = "Text (Enter = new line)"; l1.Location = new Point(12, 10); l1.Size = new Size(300, 18); Controls.Add(l1);
			tbText = new TextBox(); tbText.Multiline = true; tbText.AcceptsReturn = true; tbText.Location = new Point(12, 30); tbText.Size = new Size(496, 64);
			tbText.Font = new Font("Segoe UI", 12f); Controls.Add(tbText);

			Label l2 = new Label(); l2.Text = "Font"; l2.Location = new Point(12, 106); l2.Size = new Size(40, 20); Controls.Add(l2);
			cbFont = new ComboBox(); cbFont.DropDownStyle = ComboBoxStyle.DropDownList; cbFont.Location = new Point(56, 102); cbFont.Size = new Size(250, 24);
			cbFont.DrawMode = DrawMode.OwnerDrawFixed; cbFont.ItemHeight = 26; cbFont.DropDownHeight = 340;
			cbFont.DrawItem += DrawFontItem;
			foreach (FontFamily ff in FontFamily.Families) cbFont.Items.Add(ff.Name);
			Controls.Add(cbFont);
			cbBold = new CheckBox(); cbBold.Text = "Bold"; cbBold.Location = new Point(320, 104); cbBold.Size = new Size(60, 22); Controls.Add(cbBold);
			cbItalic = new CheckBox(); cbItalic.Text = "Italic"; cbItalic.Location = new Point(384, 104); cbItalic.Size = new Size(60, 22); Controls.Add(cbItalic);

			nHeight = Num("Letter size (mm)", 134, 1, 300, 1, 20);
			nSpacing = Num("Fill line spacing (mm)", 164, 0.05m, 5, 2, 0.3m);
			cbFill = new CheckBox(); cbFill.Text = "Fill letters with lines (otherwise outline only)"; cbFill.Location = new Point(250, 164); cbFill.Size = new Size(260, 22); Controls.Add(cbFill);
			nSpeed = Num("Speed (mm/min)", 194, 10, 6000, 0, 800);
			nPower = Num("Power (S, max " + MaxS() + ")", 224, 1, MaxS(), 0, Math.Min(800, MaxS()));

			preview = new DbPanel(); preview.Location = new Point(12, 258); preview.Size = new Size(496, 160); preview.BackColor = Color.White; preview.BorderStyle = BorderStyle.FixedSingle;
			preview.Paint += PaintPreview; Controls.Add(preview);

			Button ok = new Button(); ok.Text = "Load as job"; ok.FlatStyle = FlatStyle.System; ok.Location = new Point(300, 428); ok.Size = new Size(120, 30); ok.Click += delegate { Generate(); }; Controls.Add(ok);
			Button cancel = new Button(); cancel.Text = "Cancel"; cancel.FlatStyle = FlatStyle.System; cancel.DialogResult = DialogResult.Cancel; cancel.Location = new Point(430, 428); cancel.Size = new Size(78, 30); Controls.Add(cancel);
			CancelButton = cancel;
			Label hint = new Label(); hint.Text = "Placed at the work origin. Move or resize it in the plate view."; hint.Location = new Point(12, 434); hint.Size = new Size(280, 32); Controls.Add(hint);

			tbText.Text = Settings.GetObject<string>("TTS5S.Text", "Hello");
			string fn = Settings.GetObject<string>("TTS5S.TextFont", "Arial");
			int fi = cbFont.Items.IndexOf(fn); cbFont.SelectedIndex = fi >= 0 ? fi : (cbFont.Items.Count > 0 ? 0 : -1);
			cbBold.Checked = Settings.GetObject<bool>("TTS5S.TextBold", false);
			cbItalic.Checked = Settings.GetObject<bool>("TTS5S.TextItalic", false);

			EventHandler redraw = delegate { preview.Invalidate(); };
			tbText.TextChanged += redraw; cbFont.SelectedIndexChanged += redraw; cbBold.CheckedChanged += redraw; cbItalic.CheckedChanged += redraw;
		}

		private readonly Dictionary<string, Font> fontCache = new Dictionary<string, Font>();

		// every font name is drawn in that font, so you see what it looks like before choosing it
		private void DrawFontItem(object sender, DrawItemEventArgs e)
		{
			e.DrawBackground();
			if (e.Index < 0) return;
			string name = (string)cbFont.Items[e.Index];
			Font f;
			if (!fontCache.TryGetValue(name, out f))
			{
				try
				{
					using (FontFamily ff = new FontFamily(name))
					{
						FontStyle st = ff.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : (ff.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Italic);
						f = new Font(ff, 14f, st, GraphicsUnit.Pixel);
					}
				}
				catch { f = Font; }
				fontCache[name] = f;
			}
			using (Brush b = new SolidBrush(e.ForeColor)) e.Graphics.DrawString(name, f, b, e.Bounds.X + 4, e.Bounds.Y + 3);
			e.DrawFocusRectangle();
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing) foreach (Font f in fontCache.Values) if (f != Font) f.Dispose();
			base.Dispose(disposing);
		}

		private static int MaxS() { try { return (int)GrblCore.Configuration.MaxPWM; } catch { return 1000; } }

		private NumericUpDown Num(string label, int y, decimal min, decimal max, int dec, decimal val)
		{
			Label l = new Label(); l.Text = label; l.Location = new Point(12, y + 3); l.Size = new Size(130, 20); Controls.Add(l);
			NumericUpDown n = new NumericUpDown(); n.DecimalPlaces = dec; n.Minimum = min; n.Maximum = Math.Max(min, max); n.Value = Math.Max(min, Math.Min(n.Maximum, val));
			n.Location = new Point(146, y); n.Size = new Size(90, 22); Controls.Add(n); return n;
		}

		private FontStyle Style()
		{
			FontStyle st = FontStyle.Regular;
			if (cbBold.Checked) st |= FontStyle.Bold;
			if (cbItalic.Checked) st |= FontStyle.Italic;
			return st;
		}

		// flattened text outline in mm: bottom-left of the whole text at (0,0), y up. Each entry is a closed contour.
		private List<PointF[]> BuildContours()
		{
			List<PointF[]> res = new List<PointF[]>();
			if (string.IsNullOrEmpty(tbText.Text) || cbFont.SelectedItem == null) return res;
			using (FontFamily ff = new FontFamily((string)cbFont.SelectedItem))
			{
				FontStyle st = Style();
				if (!ff.IsStyleAvailable(st)) st = ff.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : (ff.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Italic);
				using (GraphicsPath gp = new GraphicsPath(FillMode.Alternate))
				{
					gp.AddString(tbText.Text.Replace("\r\n", "\n"), ff, (int)st, 100f, new PointF(0, 0), StringFormat.GenericTypographic);
					gp.Flatten(null, 0.05f);
					RectangleF b = gp.GetBounds();
					if (b.Width <= 0 || b.Height <= 0) return res;
					float s = (float)nHeight.Value / 100f;
					PointF[] pts = gp.PathPoints;
					using (GraphicsPathIterator it = new GraphicsPathIterator(gp))
					{
						int a, e; bool closed;
						while (it.NextSubpath(out a, out e, out closed) > 0)
						{
							List<PointF> c = new List<PointF>();
							for (int i = a; i <= e; i++) c.Add(new PointF((pts[i].X - b.Left) * s, (b.Bottom - pts[i].Y) * s));
							if (c.Count > 1) { c.Add(c[0]); res.Add(c.ToArray()); }
						}
					}
				}
			}
			return res;
		}

		private void PaintPreview(object sender, PaintEventArgs e)
		{
			try
			{
				List<PointF[]> cs = BuildContours();
				if (cs.Count == 0) return;
				float maxX = 0, maxY = 0;
				foreach (PointF[] c in cs) foreach (PointF p in c) { maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y); }
				float sc = Math.Min((preview.Width - 20) / Math.Max(maxX, 0.1f), (preview.Height - 20) / Math.Max(maxY, 0.1f));
				e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
				using (GraphicsPath gp = new GraphicsPath(FillMode.Alternate))
				{
					foreach (PointF[] c in cs)
					{
						PointF[] q = new PointF[c.Length];
						for (int i = 0; i < c.Length; i++) q[i] = new PointF(10 + c[i].X * sc, preview.Height - 10 - c[i].Y * sc);
						gp.AddPolygon(q);
					}
					e.Graphics.FillPath(Brushes.LightSteelBlue, gp);
					e.Graphics.DrawPath(Pens.Black, gp);
				}
				e.Graphics.DrawString(string.Format(CultureInfo.InvariantCulture, "{0:0.#} x {1:0.#} mm", maxX, maxY), Font, Brushes.Gray, 4, 2);
			}
			catch { }
		}

		private static string F(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

		private void Generate()
		{
			try
			{
				List<PointF[]> cs = BuildContours();
				if (cs.Count == 0) { MessageBox.Show(this, "Type some text first.", "Add text"); return; }
				Settings.SetObject("TTS5S.Text", tbText.Text); Settings.SetObject("TTS5S.TextFont", (string)cbFont.SelectedItem);
				Settings.SetObject("TTS5S.TextBold", cbBold.Checked); Settings.SetObject("TTS5S.TextItalic", cbItalic.Checked);

				StringBuilder sb = new StringBuilder();
				sb.Append("G90 G21\r\nM5\r\n");
				string speed = ((int)nSpeed.Value).ToString(CultureInfo.InvariantCulture), power = ((int)nPower.Value).ToString(CultureInfo.InvariantCulture);
				bool first = true;
				if (cbFill.Checked)
				{
					float step = (float)nSpacing.Value, minY = float.MaxValue, maxY = float.MinValue;
					foreach (PointF[] c in cs) foreach (PointF p in c) { minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y); }
					int row = 0;
					for (float y = minY + step / 2; y < maxY; y += step, row++)
					{
						List<float> xs = new List<float>();
						foreach (PointF[] c in cs)
							for (int i = 0; i + 1 < c.Length; i++)
							{
								PointF a = c[i], b = c[i + 1];
								if ((a.Y <= y && b.Y > y) || (b.Y <= y && a.Y > y)) xs.Add(a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y));
							}
						xs.Sort();
						List<float[]> segs = new List<float[]>();
						for (int i = 0; i + 1 < xs.Count; i += 2) segs.Add(new float[] { xs[i], xs[i + 1] });
						if (row % 2 == 1) { segs.Reverse(); foreach (float[] sg in segs) { float t = sg[0]; sg[0] = sg[1]; sg[1] = t; } }
						foreach (float[] sg in segs)
						{
							sb.Append("G0 X" + F(sg[0]) + " Y" + F(y) + "\r\n");
							if (first) { sb.Append("M3 S" + power + "\r\n"); }
							sb.Append("G1 X" + F(sg[1]) + " Y" + F(y) + (first ? " F" + speed : "") + "\r\n");
							first = false;
						}
					}
				}
				foreach (PointF[] c in cs)
				{
					sb.Append("G0 X" + F(c[0].X) + " Y" + F(c[0].Y) + "\r\n");
					if (first) { sb.Append("M3 S" + power + "\r\n"); }
					for (int i = 1; i < c.Length; i++)
					{
						sb.Append("G1 X" + F(c[i].X) + " Y" + F(c[i].Y) + (first ? " F" + speed : "") + "\r\n");
						first = false;
					}
				}
				sb.Append("M5\r\n");

				string path = Path.Combine(Path.GetTempPath(), "text_job.nc");
				File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
				PlatePanel.BeginAdd();
				core.OpenFile(path);
				DialogResult = DialogResult.OK;
				Close();
			}
			catch (Exception ex) { MessageBox.Show(this, "Could not create the text job: " + ex.Message, "Add text"); }
		}

		private class DbPanel : Panel { public DbPanel() { DoubleBuffered = true; ResizeRedraw = true; } }
	}
}
