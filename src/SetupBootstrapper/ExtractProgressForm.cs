using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SetupBootstrapper
{
    public sealed class ExtractProgressForm : Form
    {
        private readonly Label _lblTitle;
        private readonly Label _lblStatus;
        private readonly ProgressBar _progressBar;
        private readonly string _exePath;
        private readonly string _extractDir;

        public Exception ExtractionError { get; private set; }
        public bool ExtractionSucceeded { get; private set; }

        public ExtractProgressForm(string exePath, string extractDir)
        {
            _exePath = exePath;
            _extractDir = extractDir;

            Text = "Preparing SetupWizard";
            Size = new Size(480, 165);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            BackColor = Color.White;

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
                // Ignore if icon cannot be extracted
            }

            _lblTitle = new Label
            {
                Text = "Extracting installer files, please wait...",
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 61, 110),
                Location = new Point(20, 18),
                Size = new Size(425, 24)
            };

            _progressBar = new ProgressBar
            {
                Location = new Point(20, 52),
                Size = new Size(425, 24),
                Minimum = 0,
                Maximum = 100,
                Style = ProgressBarStyle.Continuous
            };

            _lblStatus = new Label
            {
                Text = "Initializing...",
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Color.DimGray,
                Location = new Point(20, 86),
                Size = new Size(425, 22),
                AutoEllipsis = true
            };

            Controls.Add(_lblTitle);
            Controls.Add(_progressBar);
            Controls.Add(_lblStatus);

            Shown += async (s, e) => await RunExtractionAsync();
        }

        private async Task RunExtractionAsync()
        {
            try
            {
                int lastPercent = -1;
                await Task.Run(() =>
                {
                    SfxArchiveReader.ExtractPayload(_exePath, _extractDir, (current, total, name) =>
                    {
                        int pct = total > 0 ? (int)Math.Round(current * 100.0 / total) : 0;
                        if (pct != lastPercent || current == total)
                        {
                            lastPercent = pct;
                            UpdateUi(pct, $"Extracting ({current}/{total}): {name}");
                        }
                    });
                });

                ExtractionSucceeded = true;
            }
            catch (Exception ex)
            {
                ExtractionError = ex;
                ExtractionSucceeded = false;
            }
            finally
            {
                Close();
            }
        }

        private void UpdateUi(int percent, string status)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action(() => UpdateUi(percent, status)));
                }
                catch
                {
                    // Form may be closing
                }
                return;
            }

            _progressBar.Value = Math.Max(0, Math.Min(100, percent));
            _lblStatus.Text = status;
        }
    }
}
