using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LaserGRBL
{
	// Vector icons drawn with GDI+ on a 24x24 grid: sharp at any size, follow the theme colours.
	internal static class UiIcons
	{
		public static void Draw(Graphics g, string name, RectangleF r, Color c, float stroke)
		{
			float s = Math.Min(r.Width, r.Height) / 24f;
			GraphicsState gs = g.Save();
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.TranslateTransform(r.X + (r.Width - 24f * s) / 2f, r.Y + (r.Height - 24f * s) / 2f);
			g.ScaleTransform(s, s);
			using (Pen pen = new Pen(c, stroke))
			using (Brush br = new SolidBrush(c))
			{
				pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
				switch (name)
				{
					case "menu":
						g.DrawLine(pen, 4f, 6f, 20f, 6f);
						g.DrawLine(pen, 4f, 12f, 20f, 12f);
						g.DrawLine(pen, 4f, 18f, 20f, 18f);
						break;
					case "folder":
						g.DrawPolygon(pen, new PointF[] { new PointF(3f, 7f), new PointF(9f, 7f), new PointF(11f, 9f), new PointF(21f, 9f), new PointF(21f, 19f), new PointF(3f, 19f) });
						break;
					case "image":
						Round(g, 3f, 4f, 18f, 16f, 2f, false, pen, br);
						g.FillEllipse(br, 7f, 8f, 3f, 3f);
						g.DrawLines(pen, new PointF[] { new PointF(4f, 17f), new PointF(9f, 12f), new PointF(13f, 16f), new PointF(16f, 13f), new PointF(20f, 17f) });
						break;
					case "text":
						g.DrawLine(pen, 5f, 6f, 19f, 6f);
						g.DrawLine(pen, 12f, 6f, 12f, 19f);
						g.DrawLine(pen, 9f, 19f, 15f, 19f);
						break;
					case "board":
						Round(g, 3f, 6f, 18f, 12f, 2f, false, pen, br);
						g.DrawLine(pen, 6f, 10f, 13f, 10f);
						g.DrawLine(pen, 6f, 14f, 17f, 14f);
						break;
					case "save":
						Round(g, 4f, 4f, 16f, 16f, 2f, false, pen, br);
						Round(g, 8f, 4f, 8f, 5f, 0f, false, pen, br);
						Round(g, 7f, 13f, 10f, 7f, 1f, false, pen, br);
						break;
					case "play":
						g.FillPolygon(br, new PointF[] { new PointF(8f, 5f), new PointF(19f, 12f), new PointF(8f, 19f) });
						break;
					case "stop":
						Round(g, 6f, 6f, 12f, 12f, 2f, true, pen, br);
						break;
					case "plug":
						g.DrawLine(pen, 9f, 3f, 9f, 8f);
						g.DrawLine(pen, 15f, 3f, 15f, 8f);
						Round(g, 6f, 8f, 12f, 6f, 2f, false, pen, br);
						g.DrawLines(pen, new PointF[] { new PointF(12f, 14f), new PointF(12f, 21f) });
						break;
					case "sun":
						g.DrawEllipse(pen, 8f, 8f, 8f, 8f);
						g.DrawLine(pen, 18.5f, 12f, 21.5f, 12f);
						g.DrawLine(pen, 16.6f, 16.6f, 18.72f, 18.72f);
						g.DrawLine(pen, 12f, 18.5f, 12f, 21.5f);
						g.DrawLine(pen, 7.4f, 16.6f, 5.28f, 18.72f);
						g.DrawLine(pen, 5.5f, 12f, 2.5f, 12f);
						g.DrawLine(pen, 7.4f, 7.4f, 5.28f, 5.28f);
						g.DrawLine(pen, 12f, 5.5f, 12f, 2.5f);
						g.DrawLine(pen, 16.6f, 7.4f, 18.72f, 5.28f);
						break;
					case "moon":
						g.FillPolygon(br, new PointF[] { new PointF(10.26f, 3.17f), new PointF(9.32f, 3.41f), new PointF(8.41f, 3.75f), new PointF(7.54f, 4.18f), new PointF(6.72f, 4.71f), new PointF(5.97f, 5.32f), new PointF(5.28f, 6.01f), new PointF(4.67f, 6.77f), new PointF(4.15f, 7.59f), new PointF(3.72f, 8.46f), new PointF(3.39f, 9.38f), new PointF(3.16f, 10.32f), new PointF(3.03f, 11.29f), new PointF(3f, 12.26f), new PointF(3.08f, 13.23f), new PointF(3.27f, 14.18f), new PointF(3.55f, 15.11f), new PointF(3.94f, 16f), new PointF(4.42f, 16.85f), new PointF(4.99f, 17.64f), new PointF(5.64f, 18.36f), new PointF(6.36f, 19.01f), new PointF(7.15f, 19.58f), new PointF(8f, 20.06f), new PointF(8.89f, 20.45f), new PointF(9.82f, 20.73f), new PointF(10.77f, 20.92f), new PointF(11.74f, 21f), new PointF(12.71f, 20.97f), new PointF(13.68f, 20.84f), new PointF(14.62f, 20.61f), new PointF(15.54f, 20.28f), new PointF(16.41f, 19.85f), new PointF(17.23f, 19.33f), new PointF(17.99f, 18.72f), new PointF(18.68f, 18.03f), new PointF(19.29f, 17.28f), new PointF(19.82f, 16.46f), new PointF(20.25f, 15.59f), new PointF(20.59f, 14.68f), new PointF(20.83f, 13.74f), new PointF(20.83f, 13.74f), new PointF(20.39f, 14.08f), new PointF(19.93f, 14.39f), new PointF(19.44f, 14.66f), new PointF(18.94f, 14.9f), new PointF(18.42f, 15.1f), new PointF(17.89f, 15.26f), new PointF(17.34f, 15.38f), new PointF(16.79f, 15.46f), new PointF(16.24f, 15.5f), new PointF(15.68f, 15.49f), new PointF(15.12f, 15.45f), new PointF(14.57f, 15.36f), new PointF(14.03f, 15.24f), new PointF(13.5f, 15.07f), new PointF(12.98f, 14.87f), new PointF(12.48f, 14.62f), new PointF(12f, 14.34f), new PointF(11.54f, 14.03f), new PointF(11.1f, 13.68f), new PointF(10.7f, 13.3f), new PointF(10.32f, 12.9f), new PointF(9.97f, 12.46f), new PointF(9.66f, 12f), new PointF(9.38f, 11.52f), new PointF(9.13f, 11.02f), new PointF(8.93f, 10.5f), new PointF(8.76f, 9.97f), new PointF(8.64f, 9.43f), new PointF(8.55f, 8.88f), new PointF(8.51f, 8.32f), new PointF(8.5f, 7.76f), new PointF(8.54f, 7.21f), new PointF(8.62f, 6.66f), new PointF(8.74f, 6.11f), new PointF(8.9f, 5.58f), new PointF(9.1f, 5.06f), new PointF(9.34f, 4.56f), new PointF(9.61f, 4.07f), new PointF(9.92f, 3.61f), new PointF(10.26f, 3.17f) });
						break;
					case "gear":
						g.DrawEllipse(pen, 6f, 6f, 12f, 12f);
						g.DrawEllipse(pen, 10f, 10f, 4f, 4f);
						g.DrawLine(pen, 18f, 12f, 21.5f, 12f);
						g.DrawLine(pen, 16.24f, 16.24f, 18.72f, 18.72f);
						g.DrawLine(pen, 12f, 18f, 12f, 21.5f);
						g.DrawLine(pen, 7.76f, 16.24f, 5.28f, 18.72f);
						g.DrawLine(pen, 6f, 12f, 2.5f, 12f);
						g.DrawLine(pen, 7.76f, 7.76f, 5.28f, 5.28f);
						g.DrawLine(pen, 12f, 6f, 12f, 2.5f);
						g.DrawLine(pen, 16.24f, 7.76f, 18.72f, 5.28f);
						break;
					case "focus":
						g.DrawEllipse(pen, 5f, 5f, 14f, 14f);
						g.FillEllipse(br, 10.5f, 10.5f, 3f, 3f);
						g.DrawLine(pen, 12f, 1.5f, 12f, 5f);
						g.DrawLine(pen, 12f, 19f, 12f, 22.5f);
						g.DrawLine(pen, 1.5f, 12f, 5f, 12f);
						g.DrawLine(pen, 19f, 12f, 22.5f, 12f);
						break;
					case "trace":
						Round(g, 5f, 8f, 15f, 11f, 1f, false, pen, br);
						g.FillEllipse(br, 2.5f, 5.5f, 5f, 5f);
						g.DrawLine(pen, 9f, 4f, 17f, 4f);
						g.DrawLines(pen, new PointF[] { new PointF(15f, 2f), new PointF(17f, 4f), new PointF(15f, 6f) });
						break;
					case "home":
						g.DrawLines(pen, new PointF[] { new PointF(3f, 12f), new PointF(12f, 4f), new PointF(21f, 12f) });
						g.DrawLines(pen, new PointF[] { new PointF(6f, 10.5f), new PointF(6f, 20f), new PointF(18f, 20f), new PointF(18f, 10.5f) });
						Round(g, 10f, 14f, 4f, 6f, 0f, false, pen, br);
						break;
					case "trash":
						g.DrawLine(pen, 4f, 7f, 20f, 7f);
						g.DrawLines(pen, new PointF[] { new PointF(9f, 7f), new PointF(9f, 4f), new PointF(15f, 4f), new PointF(15f, 7f) });
						g.DrawLines(pen, new PointF[] { new PointF(6f, 7f), new PointF(7f, 20f), new PointF(17f, 20f), new PointF(18f, 7f) });
						g.DrawLine(pen, 10f, 11f, 10f, 16f);
						g.DrawLine(pen, 14f, 11f, 14f, 16f);
						break;
					case "layers":
						g.DrawPolygon(pen, new PointF[] { new PointF(12f, 4f), new PointF(21f, 9f), new PointF(12f, 14f), new PointF(3f, 9f) });
						g.DrawLines(pen, new PointF[] { new PointF(3f, 13f), new PointF(12f, 18f), new PointF(21f, 13f) });
						break;
					case "pen":
						g.DrawPolygon(pen, new PointF[] { new PointF(4f, 20f), new PointF(5f, 15f), new PointF(16f, 4f), new PointF(20f, 8f), new PointF(9f, 19f) });
						g.DrawLine(pen, 14f, 6f, 18f, 10f);
						break;
					case "grid":
						Round(g, 3f, 3f, 18f, 18f, 2f, false, pen, br);
						g.DrawLine(pen, 9f, 3f, 9f, 21f);
						g.DrawLine(pen, 15f, 3f, 15f, 21f);
						g.DrawLine(pen, 3f, 9f, 21f, 9f);
						g.DrawLine(pen, 3f, 15f, 21f, 15f);
						break;
					case "cube":
						g.DrawPolygon(pen, new PointF[] { new PointF(12f, 3f), new PointF(20f, 7.5f), new PointF(20f, 16.5f), new PointF(12f, 21f), new PointF(4f, 16.5f), new PointF(4f, 7.5f) });
						g.DrawLines(pen, new PointF[] { new PointF(4f, 7.5f), new PointF(12f, 12f), new PointF(20f, 7.5f) });
						g.DrawLine(pen, 12f, 12f, 12f, 21f);
						break;
					case "zoom":
						g.DrawEllipse(pen, 4f, 4f, 12f, 12f);
						g.DrawLine(pen, 14f, 14f, 20f, 20f);
						break;
					case "rotate":
						g.DrawArc(pen, 5f, 5f, 14f, 14f, -60f, 280f);
						g.FillPolygon(br, new PointF[] { new PointF(15.5f, 2.5f), new PointF(19.5f, 8f), new PointF(12.5f, 9f) });
						break;
					case "check":
						g.DrawLines(pen, new PointF[] { new PointF(5f, 12f), new PointF(10f, 17f), new PointF(19f, 7f) });
						break;
					case "close":
						g.DrawLine(pen, 6f, 6f, 18f, 18f);
						g.DrawLine(pen, 18f, 6f, 6f, 18f);
						break;
					case "plus":
						g.DrawLine(pen, 12f, 5f, 12f, 19f);
						g.DrawLine(pen, 5f, 12f, 19f, 12f);
						break;
					case "keyboard":
						Round(g, 2f, 6f, 20f, 12f, 2f, false, pen, br);
						g.DrawLine(pen, 6f, 10f, 7f, 10f);
						g.DrawLine(pen, 10f, 10f, 11f, 10f);
						g.DrawLine(pen, 14f, 10f, 15f, 10f);
						g.DrawLine(pen, 7f, 14f, 17f, 14f);
						break;
					case "copy":
						Round(g, 9f, 9f, 12f, 12f, 2f, false, pen, br);
						Round(g, 3f, 3f, 12f, 12f, 2f, false, pen, br);
						break;
					case "help":
						g.DrawEllipse(pen, 3f, 3f, 18f, 18f);
						g.DrawLines(pen, new PointF[] { new PointF(9.3f, 9.5f), new PointF(9.8f, 8f), new PointF(12f, 7.2f), new PointF(14.2f, 8f), new PointF(14.7f, 9.7f), new PointF(12f, 12f), new PointF(12f, 13.8f) });
						g.FillEllipse(br, 11.2f, 16f, 1.7f, 1.7f);
						break;
					case "lines":
						g.DrawLine(pen, 4f, 5f, 20f, 5f);
						g.DrawLine(pen, 4f, 9f, 20f, 9f);
						g.DrawLine(pen, 4f, 13f, 20f, 13f);
						g.DrawLine(pen, 4f, 17f, 20f, 17f);
						g.DrawLine(pen, 4f, 21f, 20f, 21f);
						break;
				}
			}
			g.Restore(gs);
		}

		private static void Round(Graphics g, float x, float y, float w, float h, float r, bool fill, Pen pen, Brush br)
		{
			if (r <= 0.01f) { if (fill) g.FillRectangle(br, x, y, w, h); else g.DrawRectangle(pen, x, y, w, h); return; }
			float d = r * 2;
			using (GraphicsPath p = new GraphicsPath())
			{
				p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
				p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
				p.CloseFigure();
				if (fill) g.FillPath(br, p); else g.DrawPath(pen, p);
			}
		}
	}

	// Large, clearly labelled button with a vector icon. Stacked = icon above the label (tool rail), otherwise icon left of the label.
	internal class TileButton : Button
	{
		public string Icon = "";
		public bool Stacked;
		public bool Active;
		public bool Compact;   // smaller icon and text that wraps to two lines (for narrow buttons in the settings column)
		public string Kind = "";   // "", "primary", "danger"
		private bool hover, down;
		private static readonly Font StackFont = new Font("Segoe UI Semibold", 9.5f);
		private static readonly Font CompactFont = new Font("Segoe UI Semibold", 9.5f);
		private static readonly Font InlineFont = new Font("Segoe UI Semibold", 10.5f);

		public TileButton()
		{
			SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
			FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; TabStop = true;
			Theme.Changed += delegate { Invalidate(); };
		}

		protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
		protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
		protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
		protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
		protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
		protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
		protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
		public void Set(string icon, string text, string kind, bool active) { if (Icon != icon || Text != text || Kind != kind || Active != active) { Icon = icon; Text = text; Kind = kind; Active = active; Invalidate(); } }

		protected override void OnPaint(PaintEventArgs e)
		{
			Graphics g = e.Graphics;
			Color back = Parent != null ? Parent.BackColor : Theme.Panel;
			g.Clear(back);
			g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
			bool on = Enabled;
			Color bg, fg, ic, border = Color.Transparent;
			if (Kind == "primary") { bg = on ? (hover ? ControlPaint.Light(Theme.Accent, 0.12f) : Theme.Accent) : Theme.Border; fg = ic = on ? Theme.AccentText : Theme.Dim; }
			else if (Kind == "danger") { bg = on ? (hover ? ControlPaint.Light(Theme.Danger, 0.12f) : Theme.Danger) : Theme.Border; fg = ic = Color.White; }
			else if (Active) { bg = Blend(Theme.Card, Theme.Accent, Theme.Dark ? 0.30f : 0.16f); border = Theme.Accent; fg = Theme.Text; ic = Theme.Accent; }
			else
			{
				bg = !on ? back : (hover ? Theme.Hover : (Stacked ? back : Theme.Card));
				border = Stacked ? (hover && on ? Theme.Border : Color.Transparent) : Theme.Border;
				fg = on ? Theme.Text : Theme.Dim; ic = on ? Theme.Text : Theme.Dim;
			}
			if (down && on && Kind == "") bg = Theme.Border;
			Rectangle r = new Rectangle(1, 1, Width - 3, Height - 3);
			using (System.Drawing.Drawing2D.GraphicsPath gp = RoundRect(r, 9))
			{
				using (Brush b = new SolidBrush(bg)) g.FillPath(b, gp);
				if (border != Color.Transparent) using (Pen p = new Pen(border, Active ? 2f : 1f)) g.DrawPath(p, gp);
				if (Focused && ShowFocusCues) using (Pen p = new Pen(Theme.Accent, 2f)) g.DrawPath(p, gp);
			}
			string label = Text ?? "";
			if (Stacked)
			{
				float isz = Math.Min(36f, Height - 36f);
				UiIcons.Draw(g, Icon, new RectangleF((Width - isz) / 2f, 9f, isz, isz), ic, 1.9f);
				TextRenderer.DrawText(g, label, StackFont, new Rectangle(2, (int)isz + 12, Width - 4, Height - (int)isz - 14), fg,
					TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
			}
			else
			{
				float isz = Math.Min(Compact ? 20f : 26f, Height - 14f);
				if (Compact && !string.IsNullOrEmpty(Icon) && label.Length > 0)
				{
					UiIcons.Draw(g, Icon, new RectangleF(10f, (Height - isz) / 2f, isz, isz), ic, 2f);
					TextRenderer.DrawText(g, label, CompactFont, new Rectangle(36, 2, Width - 40, Height - 4), fg,
						TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
				}
				else if (string.IsNullOrEmpty(Icon))
					TextRenderer.DrawText(g, label, InlineFont, new Rectangle(0, 0, Width, Height), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
				else if (label.Length == 0) UiIcons.Draw(g, Icon, new RectangleF((Width - isz) / 2f, (Height - isz) / 2f, isz, isz), ic, 2f);
				else
				{
					UiIcons.Draw(g, Icon, new RectangleF(12f, (Height - isz) / 2f, isz, isz), ic, 2f);
					TextRenderer.DrawText(g, label, InlineFont, new Rectangle((int)isz + 20, 0, Width - (int)isz - 26, Height), fg,
						TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
				}
			}
		}

		private static Color Blend(Color a, Color b, float t)
		{
			return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
		}

		private static System.Drawing.Drawing2D.GraphicsPath RoundRect(Rectangle r, int rad)
		{
			int d = rad * 2; System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
			p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
			p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
			p.CloseFigure(); return p;
		}
	}

	// a section heading with an icon and an underline, drawn in the current theme
	internal class IconHeading : Control
	{
		public string Icon = "";
		public IconHeading(string icon, string text)
		{
			Icon = icon; Text = text; Height = 34;
			SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
			Theme.Changed += delegate { Invalidate(); };
		}
		protected override void OnPaint(PaintEventArgs e)
		{
			Graphics g = e.Graphics;
			g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
			g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
			UiIcons.Draw(g, Icon, new RectangleF(2f, 4f, 22f, 22f), Theme.Accent, 2f);
			TextRenderer.DrawText(g, Text, Theme.RBold, new Rectangle(32, 2, Width - 34, 26), Theme.Accent, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
			using (Pen p = new Pen(Theme.Border)) g.DrawLine(p, 0, Height - 3, Width, Height - 3);
		}
	}
}
