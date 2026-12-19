// Two Trees TTS-5S Pro additions for LaserGRBL (GPLv3, same as LaserGRBL).
// "Work material": an outline (rectangle or free polygon) of the piece sitting on the bed.
// Points are stored in MACHINE coordinates; they are saved relative to the outer bottom-left corner of the
// calibrated work area, so they come back after a restart when the work area is recalled.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace LaserGRBL
{
	internal static class WorkMaterial
	{
		private const string Key = "TTS5S.Material";
		private static readonly List<PointF> pts = new List<PointF>();
		private static readonly List<PointF> rel = new List<PointF>();   // same points measured from the plate's outer bottom-left corner
		private static bool tied;
		public static bool Closed;       // outline finished
		public static bool Capturing;    // adding points (gamepad A / Enter)
		public static event EventHandler Changed;

		public static int Count { get { return pts.Count; } }
		public static bool Has { get { return Closed && pts.Count >= 3; } }

		private static void Raise() { if (Changed != null) Changed(null, EventArgs.Empty); }

		public static void Start()
		{
			WorkArea.CancelCapture();
			pts.Clear(); rel.Clear(); tied = false; Closed = false; Capturing = true; Raise();
		}

		public static void Add(PointF machine) { if (!Capturing) return; pts.Add(machine); Raise(); }
		public static void Undo() { if (Capturing && pts.Count > 0) { pts.RemoveAt(pts.Count - 1); Raise(); } }

		public static bool Finish()
		{
			if (!Capturing || pts.Count < 3) return false;
			Capturing = false; Closed = true; Tie(); Save(); Raise();
			return true;
		}

		public static void Cancel()
		{
			if (!Capturing) return;
			Capturing = false; pts.Clear(); rel.Clear(); tied = false; Closed = false; Raise();
		}

		public static void Clear()
		{
			pts.Clear(); rel.Clear(); tied = false; Closed = false; Capturing = false; Save(); Raise();
		}

		// rectangle given in WORK coordinates
		public static void SetRect(RectangleF work, GPoint wco)
		{
			pts.Clear();
			pts.Add(new PointF(work.Left + wco.X, work.Top + wco.Y));
			pts.Add(new PointF(work.Right + wco.X, work.Top + wco.Y));
			pts.Add(new PointF(work.Right + wco.X, work.Bottom + wco.Y));
			pts.Add(new PointF(work.Left + wco.X, work.Bottom + wco.Y));
			Closed = true; Capturing = false; Tie(); Save(); Raise();
		}

		// the outline in machine coordinates (what the controller really uses)
		public static PointF[] MachinePoints() { return pts.ToArray(); }

		// move the whole outline (machine mm)
		public static void Translate(float dx, float dy)
		{
			if (pts.Count == 0) return;
			for (int i = 0; i < pts.Count; i++) pts[i] = new PointF(pts[i].X + dx, pts[i].Y + dy);
			for (int i = 0; i < rel.Count; i++) rel[i] = new PointF(rel[i].X + dx, rel[i].Y + dy);
			Raise();
		}
		public static void Commit() { Save(); }

		// stretch the outline so its bounding box becomes this rectangle (machine mm)
		public static void SetBounds(RectangleF nb)
		{
			if (pts.Count < 3 || nb.Width < 1 || nb.Height < 1) return;
			float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
			foreach (PointF p in pts) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); }
			float bw = x1 - x0, bh = y1 - y0; if (bw < 0.001f || bh < 0.001f) return;
			for (int i = 0; i < pts.Count; i++) pts[i] = new PointF(nb.Left + (pts[i].X - x0) / bw * nb.Width, nb.Top + (pts[i].Y - y0) / bh * nb.Height);
			Tie(); Raise();
		}

		// change the size of the outline, keeping its centre where it is (machine mm)
		public static void Resize(float newW, float newH)
		{
			if (pts.Count < 3 || newW < 1 || newH < 1) return;
			float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
			foreach (PointF p in pts) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); }
			float bw = x1 - x0, bh = y1 - y0; if (bw < 0.001f || bh < 0.001f) return;
			float cx = (x0 + x1) / 2f, cy = (y0 + y1) / 2f, sx = newW / bw, sy = newH / bh;
			for (int i = 0; i < pts.Count; i++) pts[i] = new PointF(cx + (pts[i].X - cx) * sx, cy + (pts[i].Y - cy) * sy);
			Tie(); Raise();
		}

		// the outline belongs to the plate: remember it relative to the plate's corner, so it follows the plate
		private static void Tie()
		{
			rel.Clear(); tied = false;
			if (!WorkArea.Calibrated) return;
			foreach (PointF p in pts) rel.Add(new PointF(p.X - WorkArea.MinX, p.Y - WorkArea.MinY));
			tied = true;
		}

		// called whenever the work area changes (recall, new calibration): the material moves with the plate
		public static void Retie()
		{
			try
			{
				if (Capturing) return;
				if (pts.Count == 0) { Restore(); return; }
				if (!Closed || !WorkArea.Calibrated) return;
				if (!tied) { Tie(); Save(); return; }
				bool ch = false;
				for (int i = 0; i < pts.Count && i < rel.Count; i++)
				{
					PointF n = new PointF(WorkArea.MinX + rel[i].X, WorkArea.MinY + rel[i].Y);
					if (Math.Abs(n.X - pts[i].X) > 0.001f || Math.Abs(n.Y - pts[i].Y) > 0.001f) { pts[i] = n; ch = true; }
				}
				if (ch) Raise();
			}
			catch { }
		}

		public static PointF[] WorkPoints(GPoint wco)
		{
			PointF[] a = pts.ToArray();
			for (int i = 0; i < a.Length; i++) a[i] = new PointF(a[i].X - wco.X, a[i].Y - wco.Y);
			return a;
		}

		public static RectangleF BoundsWork(GPoint wco)
		{
			PointF[] a = WorkPoints(wco);
			if (a.Length == 0) return RectangleF.Empty;
			float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
			foreach (PointF p in a) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); }
			return RectangleF.FromLTRB(x0, y0, x1, y1);
		}

		// even-odd point in polygon, WORK coordinates
		public static bool Contains(PointF p, GPoint wco)
		{
			PointF[] a = WorkPoints(wco);
			if (a.Length < 3) return true;
			bool inside = false;
			for (int i = 0, j = a.Length - 1; i < a.Length; j = i++)
				if ((a[i].Y > p.Y) != (a[j].Y > p.Y) && p.X < (a[j].X - a[i].X) * (p.Y - a[i].Y) / (a[j].Y - a[i].Y) + a[i].X)
					inside = !inside;
			return inside;
		}

		// ---- persistence (relative to the outer bottom-left corner of the calibrated work area)
		private static void Save()
		{
			try
			{
				if (pts.Count == 0 || !Closed) { Settings.SetObject(Key, ""); return; }
				if (!tied) Tie();
				if (!tied) return;      // no reference corner to store against
				System.Text.StringBuilder sb = new System.Text.StringBuilder();
				foreach (PointF p in rel)
					sb.Append(p.X.ToString("0.###", CultureInfo.InvariantCulture)).Append(',').Append(p.Y.ToString("0.###", CultureInfo.InvariantCulture)).Append(';');
				Settings.SetObject(Key, sb.ToString());
			}
			catch { }
		}

		// workspace support: the saved outline as text ("x,y;x,y;" relative to the outer bottom-left corner)
		public static string Serialize()
		{
			try { return Settings.GetObject<string>(Key, "") ?? ""; } catch { return ""; }
		}

		public static void Load(string text)
		{
			pts.Clear(); rel.Clear(); tied = false; Closed = false; Capturing = false;
			try { Settings.SetObject(Key, text ?? ""); } catch { }
			Raise();
			Restore();
		}

		// called when the work area becomes calibrated / is recalled
		public static void Restore()
		{
			try
			{
				if (!WorkArea.Calibrated || pts.Count > 0 || Capturing) return;
				string s = Settings.GetObject<string>(Key, "");
				if (string.IsNullOrEmpty(s)) return;
				List<PointF> r = new List<PointF>();
				foreach (string part in s.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
				{
					string[] xy = part.Split(',');
					r.Add(new PointF(WorkArea.MinX + float.Parse(xy[0], CultureInfo.InvariantCulture), WorkArea.MinY + float.Parse(xy[1], CultureInfo.InvariantCulture)));
				}
				if (r.Count < 3) return;
				pts.AddRange(r); Closed = true; Tie(); Raise();
			}
			catch { }
		}
	}
}
