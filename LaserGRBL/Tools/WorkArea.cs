// Two Trees TTS-5S Pro additions for LaserGRBL (GPLv3, same as LaserGRBL).
// Work-area calibration model + job simulation against the calibrated limits.
// The machine has no limit switches, so the limits are recorded by jogging the head
// to the four corners. Coordinates are MACHINE coordinates (MPos), valid until power cycle.

using System;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace LaserGRBL
{
	internal class LimitReport
	{
		public bool HasJob;
		public bool Calibrated;
		public int Moves;
		public int OutMoves;
		public int FirstLine = -1;          // 1-based line of the first out-of-limit move
		public PointF FirstPoint;           // work coords
		public RectangleF Job;              // work coords bounding box of every X/Y move
		public RectangleF Limit;            // work coords of the calibrated area
		public List<PointF> Path = new List<PointF>();   // work coords (sub-sampled)
		public List<bool> PathOut = new List<bool>();

		public bool Out { get { return OutMoves > 0; } }

		public string Describe()
		{
			if (!Calibrated) return "Work area not calibrated.";
			if (!HasJob) return "No job loaded.";
			if (!Out) return string.Format(CultureInfo.InvariantCulture, "Job fits inside the calibrated area ({0} moves checked).", Moves);
			return string.Format(CultureInfo.InvariantCulture,
				"Job leaves the calibrated area: {0} of {1} moves are outside. First at line {2} (X{3:0.0} Y{4:0.0}).\r\nJob spans X {5:0.0}..{6:0.0}, Y {7:0.0}..{8:0.0}; allowed X {9:0.0}..{10:0.0}, Y {11:0.0}..{12:0.0} (work coords).",
				OutMoves, Moves, FirstLine, FirstPoint.X, FirstPoint.Y,
				Job.Left, Job.Right, Job.Top, Job.Bottom, Limit.Left, Limit.Right, Limit.Top, Limit.Bottom);
		}
	}

	internal static class WorkArea
	{
		public const float Tolerance = 0.5f;   // mm
		// 0 = bottom-left, 1 = bottom-right, 2 = top-right, 3 = top-left
		public static readonly string[] Names = { "Bottom-left", "Bottom-right", "Top-right", "Top-left" };
		public static readonly PointF[] Corner = new PointF[4];
		public static readonly bool[] Have = new bool[4];
		public static event EventHandler Changed;
		private static int version;

		// guided capture: bottom-left, top-left, top-right, bottom-right (pad A button or Enter stores the head position)
		public static readonly int[] CaptureOrder = { 0, 3, 2, 1 };
		private static bool autoOrigin = true;
		public static bool AutoOrigin                         // first corner (bottom-left) also becomes the work origin
		{ get { return autoOrigin; } set { autoOrigin = value; Persist(); } }

		// ---- saved calibration (survives rebuilds, restarts and reboots) ----
		// Machine coordinates are lost when the laser is power-cycled (no homing), so what is stored is the SIZE of the
		// area plus the buffer. After a restart, put the head on the outer bottom-left corner and recall: the four
		// corners are rebuilt from that point.
		public static float SavedW, SavedH;
		public static bool HasSaved { get { return SavedW > 1 && SavedH > 1; } }
		private const string KeyW = "TTS5S.WorkArea.W", KeyH = "TTS5S.WorkArea.H", KeyBuf = "TTS5S.WorkArea.Buffer", KeyAuto = "TTS5S.WorkArea.AutoOrigin";

		static WorkArea()
		{
			try
			{
				SavedW = Settings.GetObject<float>(KeyW, 0f);
				SavedH = Settings.GetObject<float>(KeyH, 0f);
				Buffer = Settings.GetObject<float>(KeyBuf, 10f);
				autoOrigin = Settings.GetObject<bool>(KeyAuto, true);
			}
			catch { }
		}

		private static void Persist()
		{
			try
			{
				Settings.SetObject(KeyW, SavedW); Settings.SetObject(KeyH, SavedH);
				Settings.SetObject(KeyBuf, Buffer); Settings.SetObject(KeyAuto, autoOrigin);
			}
			catch { }
		}

		// rebuild the four corners from the saved size, given the machine position of the OUTER bottom-left corner
		public static void RecallFrom(PointF bottomLeft)
		{
			if (!HasSaved) return;
			Corner[0] = bottomLeft;
			Corner[1] = new PointF(bottomLeft.X + SavedW, bottomLeft.Y);
			Corner[2] = new PointF(bottomLeft.X + SavedW, bottomLeft.Y + SavedH);
			Corner[3] = new PointF(bottomLeft.X, bottomLeft.Y + SavedH);
			for (int i = 0; i < 4; i++) Have[i] = true;
			Touch();
		}
		private static readonly Regex GWord = new Regex(@"G\s*0*(\d+)(\.\d+)?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
		private static readonly Regex AxisWord = new Regex(@"([XY])\s*(-?\d*\.?\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

		// Reads X/Y out of the command TEXT (no dependence on the command's internal helper, which the sender frees
		// at any moment). Keeps the modal state: rel = G91, motion = last G0..G3. Returns true if the line moves X or Y.
		public static bool ParseMove(string line, ref bool rel, ref float x, ref float y, ref int motion)
		{
			if (string.IsNullOrEmpty(line)) return false;
			int c = line.IndexOfAny(new[] { ';', '(' });
			if (c >= 0) line = line.Substring(0, c);
			foreach (Match m in GWord.Matches(line))
			{
				if (m.Groups[2].Success) continue;           // G91.1, G38.2 ...
				int g; if (!int.TryParse(m.Groups[1].Value, out g)) continue;
				if (g == 90) rel = false; else if (g == 91) rel = true;
				else if (g >= 0 && g <= 3) motion = g;
				else if (g == 92 || g == 10) return false;    // offsets, not moves
			}
			bool has = false;
			foreach (Match m in AxisWord.Matches(line))
			{
				float v; if (!float.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) continue;
				if (char.ToUpperInvariant(m.Groups[1].Value[0]) == 'X') x = rel ? x + v : v; else y = rel ? y + v : v;
				has = true;
			}
			return has;
		}

		public static void SetSaved(float w, float h, float buffer) { SavedW = w; SavedH = h; Buffer = Math.Max(0, Math.Min(50, buffer)); Persist(); Touch(); }

		public static volatile bool Busy;                     // a file is being loaded: do not read its commands
		public static event Action<PointF> OriginRequested;   // argument: machine position of the bottom-left corner just stored
		public static bool CaptureActive;
		public static int CaptureStep;
		public static event EventHandler CaptureChanged;

		public static void StartCapture() { WorkMaterial.Cancel(); CaptureActive = true; CaptureStep = 0; RaiseCapture(); }
		public static void CancelCapture() { CaptureActive = false; RaiseCapture(); }

		public static void CaptureStore(PointF machinePos)
		{
			if (!CaptureActive) return;
			int corner = CaptureOrder[CaptureStep];
			Record(corner, machinePos);
			if (corner == 0 && AutoOrigin && OriginRequested != null) OriginRequested(machinePos);
			CaptureStep++;
			if (CaptureStep >= CaptureOrder.Length) CaptureActive = false;
			RaiseCapture();
		}

		public static string CapturePrompt
		{
			get
			{
				if (CaptureActive) return string.Format("Corner {0} of 4: move to the {1} corner, then press A (or Enter).", CaptureStep + 1, Names[CaptureOrder[CaptureStep]].ToUpperInvariant());
				return Calibrated ? "All four corners stored." : "Guided capture is off.";
			}
		}

		private static void RaiseCapture() { if (CaptureChanged != null) CaptureChanged(null, EventArgs.Empty); }

		public static bool Calibrated { get { return Have[0] && Have[1] && Have[2] && Have[3]; } }

		public static float MinX { get { return Math.Min(Math.Min(Corner[0].X, Corner[1].X), Math.Min(Corner[2].X, Corner[3].X)); } }
		public static float MaxX { get { return Math.Max(Math.Max(Corner[0].X, Corner[1].X), Math.Max(Corner[2].X, Corner[3].X)); } }
		public static float MinY { get { return Math.Min(Math.Min(Corner[0].Y, Corner[1].Y), Math.Min(Corner[2].Y, Corner[3].Y)); } }
		public static float MaxY { get { return Math.Max(Math.Max(Corner[0].Y, Corner[1].Y), Math.Max(Corner[2].Y, Corner[3].Y)); } }
		// Safety buffer: the corners you record are the outermost limits; everything the app allows
		// (job check, plate, size presets, origin) stays this far inside them on every side.
		public static float Buffer = 10f;
		public static void SetBuffer(float mm) { Buffer = Math.Max(0, Math.Min(50, mm)); Persist(); Touch(); }
		private static float Inset { get { return Math.Max(0, Math.Min(Buffer, (Math.Min(MaxX - MinX, MaxY - MinY) / 2) - 0.1f)); } }

		public static float UsableMinX { get { return MinX + Inset; } }
		public static float UsableMaxX { get { return MaxX - Inset; } }
		public static float UsableMinY { get { return MinY + Inset; } }
		public static float UsableMaxY { get { return MaxY - Inset; } }

		public static float OuterWidth { get { return Calibrated ? MaxX - MinX : 0; } }
		public static float OuterHeight { get { return Calibrated ? MaxY - MinY : 0; } }
		public static float Width { get { return Calibrated ? UsableMaxX - UsableMinX : 0; } }      // usable (inside the buffer)
		public static float Height { get { return Calibrated ? UsableMaxY - UsableMinY : 0; } }

		public static void Record(int i, PointF machinePos)
		{
			Corner[i] = machinePos; Have[i] = true;
			if (Calibrated) { SavedW = OuterWidth; SavedH = OuterHeight; Persist(); }   // calibration complete: remember the size
			Touch();
		}

		public static void Clear()
		{
			for (int i = 0; i < 4; i++) { Have[i] = false; Corner[i] = PointF.Empty; }
			Touch();
		}

		private static void Touch()
		{
			version++; cacheFile = null;
			if (Changed != null) Changed(null, EventArgs.Empty);
		}

		// allowed area in WORK coordinates for the current work offset (WCO = MPos - WPos)
		public static RectangleF LimitInWork(GPoint wco)
		{
			return RectangleF.FromLTRB(UsableMinX - wco.X, UsableMinY - wco.Y, UsableMaxX - wco.X, UsableMaxY - wco.Y);
		}

		// the outermost recorded limits (hardware side of the buffer), WORK coordinates
		public static RectangleF OuterInWork(GPoint wco)
		{
			return RectangleF.FromLTRB(MinX - wco.X, MinY - wco.Y, MaxX - wco.X, MaxY - wco.Y);
		}

		private static GrblFile cacheFile; private static int cacheVer, cacheCount; private static float cacheX, cacheY; private static LimitReport cacheRep;

		public static LimitReport Check(GrblFile file, GPoint wco)
		{
			LimitReport r = new LimitReport();
			r.Calibrated = Calibrated;
			if (Busy) return r;
			r.HasJob = file != null && file.Count > 0;
			if (!r.Calibrated || !r.HasJob) return r;

			if (file == cacheFile && cacheVer == version && cacheCount == file.Count && cacheX == wco.X && cacheY == wco.Y)
				return cacheRep;

			RectangleF lim = LimitInWork(wco);
			r.Limit = lim;
			float x = 0, y = 0;
			bool rel = false;
			float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
			int n = file.Count;
			int stride = Math.Max(1, n / 4000);
			int line = 0;

			int motion = 0;
			foreach (GrblCommand cmd in file)
			{
				line++;
				if (!ParseMove(cmd.Command, ref rel, ref x, ref y, ref motion)) continue;

				r.Moves++;
				bool isOut = x < lim.Left - Tolerance || x > lim.Right + Tolerance || y < lim.Top - Tolerance || y > lim.Bottom + Tolerance;
				if (isOut)
				{
					r.OutMoves++;
					if (r.FirstLine < 0) { r.FirstLine = line; r.FirstPoint = new PointF(x, y); }
				}
				if (x < minX) minX = x; if (x > maxX) maxX = x;
				if (y < minY) minY = y; if (y > maxY) maxY = y;
				if (r.Moves % stride == 0 || isOut && r.Path.Count < 20000 && r.Moves % 2 == 0)
				{ r.Path.Add(new PointF(x, y)); r.PathOut.Add(isOut); }
			}

			if (r.Moves > 0) r.Job = RectangleF.FromLTRB(minX, minY, maxX, maxY);
			cacheFile = file; cacheVer = version; cacheCount = n; cacheX = wco.X; cacheY = wco.Y; cacheRep = r;
			return r;
		}
	}
}
