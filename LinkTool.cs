using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Drawing;
using System.Text;
using System.Threading.Tasks;

namespace LinkTool
{
    public class MainForm : Form
    {
        private Button btnGenerate;
        private TextBox txtUrl;
        private Label lblStatus;
        private string targetProcessName = "InfinitySchool";
        
        public MainForm()
        {
            InitializeComponent();
        }

        private void InitializeComponent()
        {
            this.Text = "LinkTool by Shendy";
            this.Size = new Size(600, 320);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.BackColor = Color.FromArgb(15, 15, 20);
            this.StartPosition = FormStartPosition.CenterScreen;

            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.Padding = new Padding(20);
            this.Controls.Add(panel);

            Label titleLabel = new Label();
            titleLabel.Text = "LinkTool by Shendy";
            titleLabel.Font = new Font("Segoe UI", 18, FontStyle.Bold);
            titleLabel.ForeColor = Color.FromArgb(100, 210, 255);
            titleLabel.Dock = DockStyle.Top;
            titleLabel.Height = 50;
            panel.Controls.Add(titleLabel);

            lblStatus = new Label();
            lblStatus.Text = "Status: Ready.";
            lblStatus.Font = new Font("Segoe UI", 9, FontStyle.Italic);
            lblStatus.ForeColor = Color.FromArgb(150, 150, 160);
            lblStatus.Dock = DockStyle.Bottom;
            lblStatus.Height = 30;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            panel.Controls.Add(lblStatus);

            txtUrl = new TextBox();
            txtUrl.ReadOnly = true;
            txtUrl.BackColor = Color.FromArgb(30, 30, 40);
            txtUrl.ForeColor = Color.FromArgb(0, 255, 180);
            txtUrl.Font = new Font("Consolas", 11);
            txtUrl.BorderStyle = BorderStyle.FixedSingle;
            txtUrl.Width = 540;
            txtUrl.Location = new Point(20, 110);
            txtUrl.Text = "";
            panel.Controls.Add(txtUrl);

            btnGenerate = new Button();
            btnGenerate.Text = "Generate Link";
            btnGenerate.Font = new Font("Segoe UI", 11, FontStyle.Bold);
            btnGenerate.BackColor = Color.FromArgb(0, 120, 215);
            btnGenerate.ForeColor = Color.White;
            btnGenerate.FlatStyle = FlatStyle.Flat;
            btnGenerate.Width = 220;
            btnGenerate.Height = 50;
            btnGenerate.Location = new Point(180, 170);
            btnGenerate.Cursor = Cursors.Hand;
            btnGenerate.FlatAppearance.BorderSize = 0;
            btnGenerate.Click += BtnGenerate_Click;
            panel.Controls.Add(btnGenerate);
        }

        private async void BtnGenerate_Click(object sender, EventArgs e)
        {
            btnGenerate.Enabled = false;
            btnGenerate.Text = "Processing...";
            txtUrl.Text = "";
            UpdateStatus("Locating target process...");

            string dumpPath = null;
            try
            {
                Process process = Process.GetProcessesByName(targetProcessName).FirstOrDefault();
                if (process == null)
                {
                    UpdateStatus("Error: InfinitySchool.exe not found.");
                    MessageBox.Show("InfinitySchool.exe is not running.", "Not Found", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                dumpPath = Path.Combine(Path.GetTempPath(), "scan_" + Guid.NewGuid().ToString().Substring(0, 8) + ".dmp");
                UpdateStatus("Dumping memory (this may take a moment)...");

                bool success = await Task.Factory.StartNew(() => DumpCreator.CreateDump(process, dumpPath));
                if (!success)
                {
                    UpdateStatus("Error: Permission denied or dump failed.");
                    return;
                }

                UpdateStatus("Scanning memory strings (ASCII & Unicode)...");
                string result = await Task.Factory.StartNew(() => DumpScanner.ExtractUrl(dumpPath));

                if (!string.IsNullOrEmpty(result))
                {
                    txtUrl.Text = result;
                    Clipboard.SetText(result);
                    UpdateStatus("Success! Copied to clipboard.");
                }
                else
                {
                    UpdateStatus("Link not found in current memory.");
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("Error: " + ex.Message);
            }
            finally
            {
                // Permanent cleanup of the memory dump
                if (!string.IsNullOrEmpty(dumpPath) && File.Exists(dumpPath))
                {
                    try 
                    { 
                        File.Delete(dumpPath); 
                    } 
                    catch { /* Silence deletion errors */ }
                }

                btnGenerate.Enabled = true;
                btnGenerate.Text = "Generate Link";
            }
        }

        private void UpdateStatus(string status)
        {
            if (this.InvokeRequired)
            {
                this.Invoke(new Action(() => UpdateStatus(status)));
                return;
            }
            lblStatus.Text = status;
        }

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    public static class DumpCreator
    {
        [DllImport("dbghelp.dll", SetLastError = true)]
        private static extern bool MiniDumpWriteDump(IntPtr hProcess, uint ProcessId, IntPtr hFile, uint DumpType, IntPtr ExceptionParam, IntPtr UserStreamParam, IntPtr CallbackParam);

        public static bool CreateDump(Process p, string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                // Normal + DataSegs + PrivateReadWriteMemory is the most reliable for strings
                uint flags = 0x00000001 | 0x00000200; 
                return MiniDumpWriteDump(p.Handle, (uint)p.Id, fs.SafeFileHandle.DangerousGetHandle(), flags, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            }
        }
    }

    public static class DumpScanner
    {
        private const string TargetKeyword = "?autoplay";
        private const int WindowSize = 1024;
        private const string UrlRegex = @"https://iframe\.mediadelivery\.net/embed/(\d+)/([0-9a-fA-F-]{36})";

        public static string ExtractUrl(string dumpPath)
        {
            if (!File.Exists(dumpPath)) return null;

            List<string> found = new List<string>();
            byte[] keywordAscii = Encoding.ASCII.GetBytes(TargetKeyword);
            byte[] keywordUnicode = Encoding.Unicode.GetBytes(TargetKeyword);

            try
            {
                using (FileStream fs = new FileStream(dumpPath, FileMode.Open, FileAccess.Read))
                {
                    byte[] buffer = new byte[1024 * 1024]; // 1MB chunks
                    int read;

                    while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        // Scan for ASCII and Unicode keyword occurrences
                        ScanBuffer(buffer, read, keywordAscii, fs, found);
                        ScanBuffer(buffer, read, keywordUnicode, fs, found);
                        
                        // Overlap check to not miss keywords across chunk boundaries
                        if (fs.Position < fs.Length)
                        {
                            fs.Seek(-1024, SeekOrigin.Current);
                        }
                    }
                }
            }
            catch { }

            return found.OrderByDescending(u => u.Length).FirstOrDefault();
        }

        private static void ScanBuffer(byte[] buffer, int length, byte[] pattern, FileStream fs, List<string> output)
        {
            for (int i = 0; i <= length - pattern.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < pattern.Length; j++)
                {
                    if (buffer[i + j] != pattern[j]) { match = false; break; }
                }

                if (match)
                {
                    // Found a match, extract context
                    long globalPos = fs.Position - length + i;
                    ExtractContext(fs, globalPos, output);
                }
            }
        }

        private static void ExtractContext(FileStream fs, long pos, List<string> output)
        {
            long originalPos = fs.Position;
            long start = Math.Max(0, pos - (WindowSize / 2));
            fs.Seek(start, SeekOrigin.Begin);
            
            byte[] context = new byte[WindowSize];
            int read = fs.Read(context, 0, WindowSize);
            
            string ascii = Encoding.ASCII.GetString(context, 0, read);
            string unicode = Encoding.Unicode.GetString(context, 0, read);
            string utf8 = Encoding.UTF8.GetString(context, 0, read);

            ProcessText(ascii, output);
            ProcessText(unicode, output);
            ProcessText(utf8, output);

            fs.Seek(originalPos, SeekOrigin.Begin);
        }

        private static void ProcessText(string text, List<string> output)
        {
            if (string.IsNullOrEmpty(text)) return;
            MatchCollection matches = Regex.Matches(text, UrlRegex);
            foreach (Match m in matches)
            {
                string u = m.Value;
                if (!output.Contains(u)) output.Add(u);
            }
        }
    }
}
