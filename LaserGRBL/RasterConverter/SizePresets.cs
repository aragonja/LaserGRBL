// Two Trees TTS-5S Pro additions for LaserGRBL (GPLv3, same as LaserGRBL).
// Adds an image-size preset menu to the raster import dialog (partial class; one call in the ctor).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace LaserGRBL.RasterConverter
{
	public partial class ConvertSizeAndOptionForm
	{
		private ComboBox cbSizePreset;
		private readonly List<float[]> presetBoxes = new List<float[]>();   // {w, h} box, or {-1} full table, {-2} calibrated area

		private void InitSizePresets()
		{
			string[] names = { "Size preset...", "Fit whole table", "Fit calibrated work area", "30 x 30 mm", "50 x 50 mm", "75 x 75 mm", "100 x 100 mm", "150 x 150 mm", "200 x 200 mm", "250 x 250 mm" };
			float[][] boxes = { null, new float[] { -1 }, new float[] { -2 }, new float[] { 30, 30 }, new float[] { 50, 50 }, new float[] { 75, 75 }, new float[] { 100, 100 }, new float[] { 150, 150 }, new float[] { 200, 200 }, new float[] { 250, 250 } };

			Label lbl = new Label();
			lbl.Text = "Preset:"; lbl.AutoSize = true; lbl.Anchor = AnchorStyles.Left; lbl.Margin = new Padding(3, 6, 3, 3);

			cbSizePreset = new ComboBox();
			cbSizePreset.DropDownStyle = ComboBoxStyle.DropDownList;
			cbSizePreset.Width = 190;
			cbSizePreset.Items.AddRange(names);
			cbSizePreset.SelectedIndex = 0;
			cbSizePreset.SelectionChangeCommitted += delegate
			{
				int i = cbSizePreset.SelectedIndex;
				if (i > 0) ApplySizePreset(boxes[i]);
				cbSizePreset.SelectedIndex = 0;
			};

			FlowLayoutPanel fp = new FlowLayoutPanel();
			fp.AutoSize = true; fp.WrapContents = false; fp.Dock = DockStyle.Fill; fp.Margin = new Padding(0);
			fp.Controls.Add(lbl); fp.Controls.Add(cbSizePreset);
			tableLayoutPanel3.Controls.Add(fp, 0, 1);
			tableLayoutPanel3.SetColumnSpan(fp, 6);
		}

		// fits the image into the box; keeps the aspect ratio when the proportion lock is on
		private void ApplySizePreset(float[] box)
		{
			float tw = 1000, th = 1000;
			try { tw = (float)GrblCore.Configuration.TableWidth; th = (float)GrblCore.Configuration.TableHeight; } catch { }
			float bw, bh;
			if (box[0] == -1) { bw = tw; bh = th; }
			else if (box[0] == -2)
			{
				if (!WorkArea.Calibrated) { MessageBox.Show(this, "Calibrate the work area first (Grbl > Work area calibration).", "Size preset"); return; }
				bw = WorkArea.Width; bh = WorkArea.Height;
			}
			else { bw = box[0]; bh = box[1]; }

			bw = Math.Min(bw, tw); bh = Math.Min(bh, th);
			float w = bw, h = bh;
			if (KeepSizeRatio)
			{
				w = bw; h = IP.WidthToHeight(w);
				if (h > bh) { h = bh; w = IP.HeightToWidht(h); }
			}
			IISizeW.CurrentValue = Math.Min(w, tw);
			IISizeH.CurrentValue = Math.Min(h, th);
		}
	}
}
