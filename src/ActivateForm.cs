using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace BankBrowser
{
    /// <summary>
    /// 활성화 모드: 더블클릭하면 보안 프로그램을 켜고 작은 창을 띄운다.
    /// 은행 업무는 평소 쓰던 브라우저에서 하고, 이 창을 닫으면 보안 프로그램을 모두 끈다.
    /// </summary>
    public class ActivateForm : Form
    {
        public const string MutexName = @"Local\BankBrowser.Activate";
        public const string ShowEventName = @"Local\BankBrowser.ActivateShow";

        [DllImport("user32.dll")] static extern bool FlashWindow(IntPtr hwnd, bool invert);

        enum Phase { Starting, On, Stopping, Done }

        readonly Label lblTitle, lblInfo;
        readonly Button btnStop;
        readonly NotifyIcon tray;
        readonly System.Windows.Forms.Timer clock;
        readonly EventWaitHandle showEvent;
        DateTime startedAt;
        Phase phase = Phase.Starting;
        int nextReminderMin = 120;
        float scale = 1f;

        public ActivateForm(EventWaitHandle showEvent)
        {
            this.showEvent = showEvent;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;

            Text = "은행 보안 프로그램";
            Icon = Program.AppIcon;
            Font = new Font("Malgun Gothic", 9F);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(S(360), S(150));
            BackColor = Color.White;

            lblTitle = new Label
            {
                AutoSize = false, Location = new Point(S(16), S(14)), Size = new Size(S(330), S(26)),
                Font = new Font("Malgun Gothic", 12F, FontStyle.Bold), Text = "보안 프로그램을 켜는 중..."
            };
            lblInfo = new Label
            {
                AutoSize = false, Location = new Point(S(16), S(44)), Size = new Size(S(330), S(46)),
                ForeColor = Color.DimGray, Text = "잠시만 기다려 주세요."
            };
            btnStop = new Button
            {
                Text = "다 썼어요, 끄기", Location = new Point(S(16), S(98)), Size = new Size(S(328), S(38)),
                Font = new Font("Malgun Gothic", 10F, FontStyle.Bold), Enabled = false
            };
            btnStop.Click += delegate { Close(); };
            Controls.Add(lblTitle);
            Controls.Add(lblInfo);
            Controls.Add(btnStop);

            var menu = new ContextMenuStrip();
            menu.Items.Add("창 보기", null, delegate { ShowFront(); });
            menu.Items.Add("다 썼어요, 끄기", null, delegate { Close(); });
            tray = new NotifyIcon { Icon = Program.AppIcon, Text = "은행 보안 프로그램 켜는 중", ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += delegate { ShowFront(); };

            clock = new System.Windows.Forms.Timer { Interval = 15000 };
            clock.Tick += delegate { Tick(); };
        }

        int S(int v) { return (int)Math.Round(v * scale); }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - S(16), wa.Bottom - Height - S(16));

            // 아이콘을 다시 더블클릭하면 이 창을 앞으로 가져온다
            var t = new Thread(delegate ()
            {
                while (true)
                {
                    try { showEvent.WaitOne(); } catch { return; }
                    try { BeginInvoke((MethodInvoker)ShowFront); } catch { return; }
                }
            }) { IsBackground = true };
            t.Start();

            new Thread(StartWork) { IsBackground = true }.Start();
        }

        void StartWork()
        {
            try
            {
                var st = AppState.Load();
                if (!Engine.RunHelperTask("SvcStart"))
                {
                    Log.Write("예약 작업 실패 → 관리자 권한으로 직접 실행");
                    Program.RunElevated("--svcstart", true);
                }
                Engine.StartUserItems(st);
                Log.Write("활성화 창: 보안 프로그램 켬");
            }
            catch (Exception ex) { Log.Write("활성화 켜기 오류: " + ex); }

            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    phase = Phase.On;
                    startedAt = DateTime.Now;
                    btnStop.Enabled = true;
                    lblInfo.Text = "평소 쓰던 브라우저에서 은행·관공서 업무를 보세요.\n다 쓰면 아래 버튼이나 창의 X를 누르면 모두 꺼집니다.";
                    UpdateTitle();
                    clock.Start();
                    tray.ShowBalloonTip(4000, "은행 보안 프로그램 켜짐", "다 쓰면 이 창을 닫아 주세요. 보안 프로그램이 모두 꺼집니다.", ToolTipIcon.Info);
                });
            }
            catch { }
        }

        void UpdateTitle()
        {
            int min = (int)(DateTime.Now - startedAt).TotalMinutes;
            string t = min < 1 ? "방금 켜짐" : min + "분째";
            lblTitle.Text = "● 보안 프로그램 켜짐 · " + t;
            tray.Text = "은행 보안 프로그램 켜짐 (" + t + ")";
            Text = "은행 보안 켜짐 · " + t;
        }

        void Tick()
        {
            if (phase != Phase.On) return;
            UpdateTitle();
            int min = (int)(DateTime.Now - startedAt).TotalMinutes;
            if (min >= nextReminderMin)
            {
                nextReminderMin += 60;
                tray.ShowBalloonTip(8000, "아직 쓰고 계세요?",
                    "보안 프로그램이 " + min + "분째 켜져 있어요. 다 쓰셨으면 '끄기'를 눌러 주세요.", ToolTipIcon.Warning);
                ShowFront();
                try { FlashWindow(Handle, true); } catch { }
            }
        }

        void ShowFront()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Show();
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 윈도우 종료·로그오프: 재부팅하면 어차피 꺼진 상태로 시작하므로 그냥 닫는다
            if (e.CloseReason == CloseReason.WindowsShutDown || phase == Phase.Done)
            {
                Cleanup();
                base.OnFormClosing(e);
                return;
            }
            e.Cancel = true;
            if (phase == Phase.Starting || phase == Phase.Stopping) return;   // 켜는/끄는 중에는 기다린다

            phase = Phase.Stopping;
            clock.Stop();
            btnStop.Enabled = false;
            lblTitle.Text = "보안 프로그램을 끄는 중...";
            lblInfo.Text = "잠시만 기다려 주세요. 끝나면 창이 저절로 닫힙니다.";
            tray.Text = "은행 보안 프로그램 끄는 중";
            new Thread(StopWork) { IsBackground = true }.Start();
        }

        void StopWork()
        {
            try
            {
                var st = AppState.Load();
                if (Engine.AnyBankProfileRunning(st))
                {
                    Log.Write("활성화 창 닫음: 은행 전용 브라우저가 열려 있어서 보안 프로그램은 그대로 둠");
                }
                else
                {
                    Engine.KillSecurityProcesses(st, false);
                    if (!Engine.RunHelperTask("SvcStop")) Program.RunElevated("--svcstop", true);
                    Log.Write("활성화 창: 보안 프로그램 끔");
                }
            }
            catch (Exception ex) { Log.Write("활성화 끄기 오류: " + ex); }

            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    phase = Phase.Done;
                    Close();
                });
            }
            catch { }
        }

        void Cleanup()
        {
            try { clock.Stop(); } catch { }
            try { tray.Visible = false; tray.Dispose(); } catch { }
        }
    }
}
