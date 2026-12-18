using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace LaserGRBL
{
	// Step-by-step set-up guide: from connecting the laser to pressing Start. Every step has buttons that do the step for you.
	internal class GuideForm : Form
	{
		private class Act
		{
			public string Icon, Text; public Action Run;
			public Act(string icon, string text, Action run) { Icon = icon; Text = text; Run = run; }
		}
		private class Step
		{
			public string Icon, Title, Body; public Act[] Acts;
			public Step(string icon, string title, string body, params Act[] acts) { Icon = icon; Title = title; Body = body; Acts = acts; }
		}

		private static GuideForm inst;
		private readonly GrblCore core;
		private readonly List<Step> steps = new List<Step>();
		private readonly List<TileButton> stepBtns = new List<TileButton>();
		private Panel left, rightP;
		private Label lblCount, lblTitle, lblBody;
		private FlowLayoutPanel acts;
		private TileButton btnBack, btnNext;
		private CheckBox chkAuto;
		private int cur;
		private EventHandler themeHandler;

		internal static void Open(Form owner, GrblCore core)
		{
			if (inst != null && !inst.IsDisposed) { inst.Activate(); return; }
			inst = new GuideForm(owner, core);
			inst.Show(owner);
		}

		private GuideForm(Form owner, GrblCore c)
		{
			core = c;
			Text = "Set-up guide"; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
			ClientSize = new Size(980, 620); StartPosition = FormStartPosition.Manual; Font = Theme.UI;
			try { Location = new Point(Math.Max(0, owner.Left + (owner.Width - Width) / 2), Math.Max(0, owner.Top + (owner.Height - Height) / 2)); } catch { }
			BuildSteps();
			BuildUi();
			themeHandler = delegate { Restyle(); };
			Theme.Changed += themeHandler;
			FormClosed += delegate { Theme.Changed -= themeHandler; inst = null; };
			Restyle();
			ShowStep(0);
		}

		private static void Guard(Action a) { try { a(); } catch (Exception ex) { MessageBox.Show(ex.Message, "Set-up guide"); } }

		private void BuildSteps()
		{
			steps.Add(new Step("plug", "Connect the laser",
				"1.  Plug the USB cable into the laser and your computer, then switch the laser on.\r\n\r\n" +
				"2.  Click Connect at the top right (or the button below). When it works, the button turns green and says Connected: Idle.\r\n\r\n" +
				"If it will not connect: open Classic controls (top right) and check the port, for example COM4, and the speed 115200 in the panel at the bottom.",
				new Act("plug", "Connect now", delegate { Guard(Workbench.DoConnect); }),
				new Act("gear", "Show classic controls", delegate { Workbench.ToggleDrawer(true); })));

			steps.Add(new Step("home", "Set the work area",
				"The laser has no home switch, so it has to be told where its corner is.\r\n\r\n" +
				"First time ever:  run the guided calibration. It asks you to move the head to each of the four corners.\r\n\r\n" +
				"After every restart:  move the head by hand (or with the arrow buttons or the gamepad) to the OUTER bottom-left corner of the plate, then click Recall area. Your saved size is restored from that corner.\r\n\r\n" +
				"Recommended:  when the four corners are set, press Write size to $130/$131 in the calibration window. The laser then remembers the size, so Recall area can restore it after a restart.",
				new Act("home", "Recall area now", delegate { Guard(LaserExtras.RecallSavedArea); }),
				new Act("grid", "Guided calibration...", delegate { Guard(delegate { WorkAreaForm.Open(Workbench.Main, core, true); }); }),
				new Act("save", "Calibration window", delegate { Guard(delegate { WorkAreaForm.Open(Workbench.Main, core, false); }); })));

			steps.Add(new Step("board", "Add your work material",
				"Work material is the piece of wood or other material you are engraving. The program warns you when the design leaves it.\r\n\r\n" +
				"Click Material on the left, then choose:\r\n" +
				"   Rectangle:  type the width and height.\r\n" +
				"   Outline:  drive the laser head to each corner (arrow buttons or gamepad) and add a point at every corner.\r\n\r\n" +
				"Then click Trace edge. A weak beam walks around the outline so you can check, on the real piece, that it sits where you expect.",
				new Act("board", "Draw a rectangle...", delegate { Workbench.ShowDesignTab("material"); PlatePanel.MaterialRectangle(); }),
				new Act("pen", "Outline with the head", delegate { Workbench.ShowDesignTab("material"); PlatePanel.MaterialOutline(); }),
				new Act("trace", "Trace edge", delegate { Guard(LaserExtras.TraceMaterial); })));

			steps.Add(new Step("image", "Add an image or text",
				"Image:  opens a picture or a laser file and places it on the plate.\r\n\r\n" +
				"Text:  type your words and pick a font. Every font shows how it will look.\r\n\r\n" +
				"The design appears in the middle of the plate. If the picture has a background you do not want burned, tick Remove image background in the Design tab (it is on by default).",
				new Act("image", "Add image", delegate { Guard(delegate { core.OpenFile(); }); }),
				new Act("text", "Add text", delegate { Guard(delegate { TextForm.Open(Workbench.Main, core); }); })));

			steps.Add(new Step("pen", "Place your design",
				"Drag the design on the plate to move it. Drag a corner to resize it and the green dot to rotate it. Or type exact numbers in the Design tab.\r\n\r\n" +
				"Live laser head follows the design:  when it is ticked, the laser head moves over your piece to the middle of the design while you drag. That shows exactly where it will land. Turn on Focus beam (left) to see a weak dot.\r\n\r\n" +
				"Arrange:  Center on material and Fit to material put the design in the right place with one click.\r\n\r\n" +
				"Duplicate:  right-click the design and choose Duplicate image, or press Duplicate on the left, to make several copies in a row.",
				new Act("pen", "Show design settings", delegate { Workbench.ShowDesignTab("design"); }),
				new Act("copy", "Duplicate...", delegate { PlatePanel.Duplicate(); })));

			steps.Add(new Step("lines", "Check the line spacing",
				"The laser engraves a picture as many thin lines. Click Line spacing on the left to preview them on the plate.\r\n\r\n" +
				"Lines closer together than the laser spot blend into a solid fill. Lines further apart leave gaps. Try the 0.05 to 0.30 mm buttons to see the difference.\r\n\r\n" +
				"The real spacing is chosen when you import the picture (Quality / line interval), not in this preview.",
				new Act("lines", "Show line spacing", delegate { Workbench.ShowDesignTab("spacing"); })));

			steps.Add(new Step("play", "Start engraving",
				"Before you start:  safety glasses on, material fixed in place, ventilation or air assist running, and never leave the laser alone.\r\n\r\n" +
				"1.  Turn Focus beam off.\r\n" +
				"2.  Check Job power override on the Machine tab. 100% is normal.\r\n" +
				"3.  Click Start engraving at the top. The green line under the top bar shows progress. Click Stop at any time.\r\n\r\n" +
				"Click Save at the top to keep everything on the plate (design, material and positions) for next time.",
				new Act("gear", "Open the Machine tab", delegate { Workbench.ShowMachineTab(); }),
				new Act("save", "Save workspace", delegate { PlatePanel.SaveWorkspace(); })));
		}

		private void BuildUi()
		{
			left = new Panel(); left.Dock = DockStyle.Left; left.Width = 290;
			Label h = new Label(); h.Text = "SET-UP GUIDE"; h.Tag = "h"; h.Location = new Point(18, 16); h.Size = new Size(250, 24); left.Controls.Add(h);
			for (int i = 0; i < steps.Count; i++)
			{
				int idx = i;
				TileButton b = new TileButton(); b.Icon = steps[i].Icon; b.Text = (i + 1) + "   " + steps[i].Title; b.Size = new Size(262, 52); b.Location = new Point(14, 52 + i * 60);
				b.Click += delegate { ShowStep(idx); };
				left.Controls.Add(b); stepBtns.Add(b);
			}
			rightP = new Panel(); rightP.Dock = DockStyle.Fill;
			lblCount = new Label(); lblCount.Tag = "dim"; lblCount.Location = new Point(34, 24); lblCount.Size = new Size(400, 22);
			lblTitle = new Label(); lblTitle.Tag = "title"; lblTitle.Font = new Font("Segoe UI Semibold", 18f); lblTitle.Location = new Point(32, 48); lblTitle.Size = new Size(600, 44);
			lblBody = new Label(); lblBody.Font = new Font("Segoe UI", 12f); lblBody.Location = new Point(34, 104); lblBody.Size = new Size(620, 330);
			acts = new FlowLayoutPanel(); acts.Location = new Point(34, 438); acts.Size = new Size(650, 108); acts.WrapContents = true;
			btnBack = new TileButton(); btnBack.Icon = ""; btnBack.Text = "Back"; btnBack.Size = new Size(120, 46); btnBack.Location = new Point(400, 556); btnBack.Click += delegate { ShowStep(cur - 1); };
			btnNext = new TileButton(); btnNext.Icon = "check"; btnNext.Text = "Next"; btnNext.Kind = "primary"; btnNext.Size = new Size(150, 46); btnNext.Location = new Point(534, 556); btnNext.Click += delegate { if (cur >= steps.Count - 1) Close(); else ShowStep(cur + 1); };
			chkAuto = new CheckBox(); chkAuto.Text = "Show this guide when the program starts"; chkAuto.Location = new Point(34, 566); chkAuto.Size = new Size(340, 26);
			try { chkAuto.Checked = Settings.GetObject<bool>("TTS5S.GuideAuto", true); } catch { chkAuto.Checked = true; }
			chkAuto.Click += delegate { try { Settings.SetObject("TTS5S.GuideAuto", chkAuto.Checked); } catch { } };
			rightP.Controls.AddRange(new Control[] { lblCount, lblTitle, lblBody, acts, btnBack, btnNext, chkAuto });
			Controls.Add(rightP); Controls.Add(left);
		}

		private void ShowStep(int i)
		{
			if (i < 0 || i >= steps.Count) return;
			cur = i; Step s = steps[i];
			lblCount.Text = "Step " + (i + 1) + " of " + steps.Count;
			lblTitle.Text = s.Title; lblBody.Text = s.Body;
			acts.Controls.Clear();
			foreach (Act a in s.Acts)
			{
				Act act = a;
				TileButton b = new TileButton(); b.Icon = act.Icon; b.Text = act.Text; b.Size = new Size(Math.Max(170, act.Text.Length * 9 + 64), 46); b.Margin = new Padding(0, 0, 10, 8);
				b.Click += delegate { act.Run(); };
				acts.Controls.Add(b);
			}
			for (int k = 0; k < stepBtns.Count; k++) { stepBtns[k].Active = k == i; stepBtns[k].Invalidate(); }
			btnBack.Enabled = i > 0;
			btnNext.Text = i == steps.Count - 1 ? "Done" : "Next";
			btnNext.Invalidate();
		}

		private void Restyle()
		{
			BackColor = Theme.Window; ForeColor = Theme.Text;
			Theme.Style(left); Theme.Style(rightP);
			left.BackColor = Theme.Panel; rightP.BackColor = Theme.Window; acts.BackColor = Theme.Window;
			lblTitle.Font = new Font("Segoe UI Semibold", 18f); lblBody.Font = new Font("Segoe UI", 12f);
			Invalidate(true);
		}
	}
}
