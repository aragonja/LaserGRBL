// Two Trees TTS-5S Pro additions for LaserGRBL (GPLv3, same as LaserGRBL).
// One dark and one light palette (OrcaSlicer-like dark, Cricut-like light) with a single accent colour,
// and a helper that restyles a whole control tree (flat buttons, flat inputs, consistent fonts).

using System;
using System.Drawing;
using System.Windows.Forms;

namespace LaserGRBL
{
	internal static class Theme
	{
		public static bool Dark { get; private set; }
		public static event EventHandler Changed;

		public static Color Window, Panel, Card, Input, Border, Text, Dim, Accent, AccentText, Danger, Canvas, Plate, GridMinor, GridMajor, Hover;
		public static readonly Font UI = new Font("Segoe UI", 9f);
		public static readonly Font Small = new Font("Segoe UI", 8.25f);
		public static readonly Font Bold = new Font("Segoe UI Semibold", 9f);
		public static readonly Font Big = new Font("Segoe UI Semibold", 10.5f);
		// roomier fonts for the settings column (controls whose Name is "roomy" and everything inside them)
		public static readonly Font RUI = new Font("Segoe UI", 10.5f);
		public static readonly Font RSmall = new Font("Segoe UI", 9.5f);
		public static readonly Font RBold = new Font("Segoe UI Semibold", 10.5f);
		public static readonly Font RBig = new Font("Segoe UI Semibold", 13f);
		private static bool roomy;

		static Theme()
		{
			try { Dark = Settings.GetObject<bool>("TTS5S.ThemeDark", true); } catch { Dark = true; }
			Load();
		}

		private static void Load()
		{
			if (Dark)
			{
				Window = Color.FromArgb(30, 31, 34);   Panel = Color.FromArgb(38, 40, 44);   Card = Color.FromArgb(48, 50, 56);  Input = Color.FromArgb(27, 29, 33);
				Border = Color.FromArgb(66, 69, 77);   Text = Color.FromArgb(232, 234, 238); Dim = Color.FromArgb(150, 156, 168);
				Canvas = Color.FromArgb(24, 26, 30);   Plate = Color.FromArgb(44, 50, 58);   GridMinor = Color.FromArgb(56, 64, 74); GridMajor = Color.FromArgb(86, 98, 112);
				Hover = Color.FromArgb(60, 63, 70);
			}
			else
			{
				Window = Color.FromArgb(240, 242, 245); Panel = Color.FromArgb(255, 255, 255); Card = Color.FromArgb(244, 246, 249); Input = Color.FromArgb(255, 255, 255);
				Border = Color.FromArgb(218, 222, 229); Text = Color.FromArgb(30, 34, 42);     Dim = Color.FromArgb(108, 116, 130);
				Canvas = Color.FromArgb(232, 236, 241); Plate = Color.FromArgb(252, 253, 254); GridMinor = Color.FromArgb(226, 230, 236); GridMajor = Color.FromArgb(196, 202, 212);
				Hover = Color.FromArgb(230, 233, 238);
			}
			Accent = Color.FromArgb(0, 168, 70); AccentText = Color.White; Danger = Color.FromArgb(214, 72, 72);
		}

		public static void Set(bool dark)
		{
			Dark = dark;
			try { Settings.SetObject("TTS5S.ThemeDark", dark); } catch { }
			Load();
			if (Changed != null) Changed(null, EventArgs.Empty);
		}

		public static void Toggle() { Set(!Dark); }

		// Tag values understood: "h" section heading, "dim" secondary text, "line" 1px separator, "primary" / "danger" buttons, "card" card background
		public static void Style(Control c)
		{
			if (c == null) return;
			bool wasRoomy = roomy;
			if (c.Name == "roomy") roomy = true;
			Font fUI = roomy ? RUI : UI, fSmall = roomy ? RSmall : Small, fBold = roomy ? RBold : Bold, fBig = roomy ? RBig : Big;
			string tag = c.Tag as string;
			try
			{
				if (c is Button)
				{
					Button b = (Button)c;
					b.UseVisualStyleBackColor = false; b.FlatStyle = FlatStyle.Flat; b.Font = fUI;
					b.FlatAppearance.BorderSize = 1; b.Cursor = Cursors.Hand;
					if (tag == "primary") { b.BackColor = Accent; b.ForeColor = AccentText; b.FlatAppearance.BorderColor = Accent; b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(Accent, 0.15f); b.Font = fBold; }
					else if (tag == "danger") { b.BackColor = Danger; b.ForeColor = Color.White; b.FlatAppearance.BorderColor = Danger; b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(Danger, 0.15f); b.Font = fBold; }
					else if (tag == "flat") { b.BackColor = Panel; b.ForeColor = Text; b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = Hover; }
					else { b.BackColor = Card; b.ForeColor = Text; b.FlatAppearance.BorderColor = Border; b.FlatAppearance.MouseOverBackColor = Hover; }
				}
				else if (c is Label)
				{
					c.BackColor = Color.Transparent;
					if (tag == "h") { c.ForeColor = Accent; c.Font = fBold; }
					else if (tag == "dim") { c.ForeColor = Dim; c.Font = fSmall; }
					else if (tag == "title") { c.ForeColor = Text; c.Font = fBig; }
					else { c.ForeColor = Text; c.Font = fUI; }
				}
				else if (c is CheckBox || c is RadioButton) { c.ForeColor = Text; c.BackColor = Color.Transparent; c.Font = fUI; }
				else if (c is NumericUpDown || c is TextBox || c is ComboBox) { c.BackColor = Input; c.ForeColor = Text; c.Font = fUI; }
				else if (c is ListBox) { c.BackColor = Panel; c.ForeColor = Text; c.Font = fUI; ((ListBox)c).BorderStyle = BorderStyle.None; }
				else if (c is TrackBar) { c.BackColor = Panel; }
				else if (c is ToolStrip)
				{
					ToolStrip ts = (ToolStrip)c;
					ts.BackColor = Panel; ts.ForeColor = Text; ts.Font = fUI;
					foreach (ToolStripItem it in ts.Items)
					{
						it.ForeColor = Text;
						ToolStripLabel tl = it as ToolStripLabel;
						if (tl != null && tl.Font.Bold) { tl.ForeColor = Accent; tl.Font = fBold; }
						ToolStripControlHost host = it as ToolStripControlHost;
						if (host != null && host.Control is TrackBar) host.Control.BackColor = Panel;
					}
				}
				else if (c is Panel || c is UserControl || c is FlowLayoutPanel || c is TableLayoutPanel)
				{
					if (tag == "line") c.BackColor = Border;
					else if (tag == "card") c.BackColor = Card;
					else if (tag == "window") c.BackColor = Window;
					else if (tag == "canvas") { }   // painted by its owner
					else c.BackColor = Panel;
					c.ForeColor = Text;
				}
			}
			catch { }
			foreach (Control k in c.Controls) Style(k);
			roomy = wasRoomy;
		}
	}
}
