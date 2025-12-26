using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PhotoArranger.Common;

namespace PhotoArranger
{
    public partial class frmMain : Form
    {
        #region 전역 변수 선언
        // 폼 닫기 버튼 비활성화
        private const int MF_BYPOSITION = 0x400;
        [DllImport("user32.dll")]
        private static extern int RemoveMenu(IntPtr hMenu, int nPosition, int wFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetSystemMenu(IntPtr hWnd, bool bRevert);

        [DllImport("user32.dll")]
        private static extern int GetMenuItemCount(IntPtr hWnd);

        IniManager _Ini = new IniManager();
        LogManager _Log = new LogManager();
        LogManager _LogErr = new LogManager();

        bool _Work = false;

        string _FileExtension;
        string _SourcePaths;
        string _TargetPath;

        #endregion

        public frmMain()
        {
            InitializeComponent();
        }

        private async Task<int> ArrangeFileAsync(string fileExtension, string sourcePaths, string targetPath)
        {
            try
            {
                lstLogText("[START__] Start Task", false);
                UpdateProgressLabel(0); // 초기화 0%

                // 1. 소스 경로 분할
                string[] sourceDirs = sourcePaths.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
                if (sourceDirs.Length == 0) return SafeExit("[DEBUG__] Source 폴더 경로 탐색 불가", 1);                    
                

                // 전체 파일 수 계산
                int totalFiles = 0;
                foreach (string dir in sourceDirs)
                {
                    if (!_Work) return SafeExit("[DEBUG__] 작업 중지 요청", 0);
                    if (Directory.Exists(dir))
                    {
                        totalFiles += Directory.GetFiles(dir, fileExtension, SearchOption.AllDirectories).Length;
                    }
                }

                if (totalFiles == 0) return SafeExit($"[WARN___] No {fileExtension} files found", 0);
                lstLogText($"[DEBUG__] : Target Files Count : {totalFiles}", false);

                // UI 초기화
                SafeUpdateUI(() => {
                    progressBar.Maximum = totalFiles;
                    progressBar.Value = 0;
                });

                int processedFiles = 0;

                // 2. 디렉토리 처리
                foreach (string sourceDir in sourceDirs)
                {
                    if (!_Work) return SafeExit("[INFO___] 작업 중지됨", 0);

                    if (!Directory.Exists(sourceDir))
                    {
                        lstLogText($"[WARN___] Directory not found: {sourceDir}", false);
                        continue;
                    }

                    lstLogText($"[PROCESS] Processing directory: {sourceDir}", false);

                    foreach (string sourceFile in Directory.GetFiles(sourceDir, fileExtension, SearchOption.AllDirectories))
                    {
                        if (!_Work) return SafeExit("[INFO] 작업 중지됨", 0);

                        string fileName = Path.GetFileName(sourceFile);

                        string category = GetMediaCategory(fileName);

                        string year;
                        string month;
                        string newTargetPath;

                        // 1️. 파일명 기준
                        if (HasDate(fileName, out year, out month) == DateParseResult.YearMonth)
                        {
                            newTargetPath = Path.Combine(targetPath, category, year, month);
                        }
                        // 2️. EXIF 기준
                        else if (TryGetDateFromExif(sourceFile, out year, out month))
                        {
                            newTargetPath = Path.Combine(targetPath, category, year, month);
                        }
                        // 3️. 수정한 날짜 기준
                        else
                        {
                            DateTime lastWrite = File.GetLastWriteTime(sourceFile);

                            if (lastWrite.Year > 1980) // 의미 없는 기본값 방지
                            {
                                year = lastWrite.Year.ToString();
                                month = lastWrite.Month.ToString("D2");
                                newTargetPath = Path.Combine(targetPath, category, year, month);
                            }
                            // 4️. 진짜 전부 실패
                            else
                            {
                                newTargetPath = Path.Combine(targetPath, category, "etc");
                            }
                        }

                        if (!Directory.Exists(newTargetPath))
                        {
                            Directory.CreateDirectory(newTargetPath);
                            lstLogText($"[CREATE__] 폴더 생성: {newTargetPath}", false);
                        }

                        try
                        {
                            string targetFile = Path.Combine(newTargetPath, fileName);

                            if (File.Exists(targetFile))
                            {
                                lstLogText($"[SKIP___] 이미 존재: {targetFile}", false);
                            }
                            else
                            {
                                lstLogText($"[COPY___] {sourceFile} -> {targetFile}", false);
                                File.Copy(sourceFile, targetFile);
                            }

                            // 4. 진행률 업데이트
                            processedFiles++;
                            int percent = (int)((double)processedFiles / totalFiles * 100);

                            SafeUpdateUI(() =>
                            {
                                progressBar.Value = processedFiles;
                                lbProgress.Text = $"{percent}% ({processedFiles}/{totalFiles})";
                            });
                        }
                        catch (Exception fileEx)
                        {
                            lstLogText($"[ERROR__] {fileName}: {fileEx.Message}", false);
                        }

                    }
                }

                SafeUpdateUI(() => {
                    progressBar.Value = progressBar.Maximum;
                    lbProgress.Text = "100% (완료)";
                    tsbOpenLogFolder.Enabled = true;
                    tsbStart.Enabled = true;
                    tsbStop.Enabled = false;
                    tsbExit.Enabled = true;
                    tsbOpenINIFile.Enabled = true;
                    tsStatusLabel.Text = "Task Complete";

                });
                lstLogText("[FINISH__] 작업 완료", false);
                return 1;
            }
            catch (Exception ex)
            {
                lstLogText($"[FATAL__] {ex.Message}", false);
                return 0;
            }
        }

        public enum DateParseResult
        {
            None,
            Year,
            YearMonth
        }

        DateTime? GetTakenDate(string filePath)
        {
            try
            {
                using (Image img = Image.FromFile(filePath))
                {
                    // DateTimeOriginal
                    const int PropertyTagExifDTOrig = 0x9003;

                    if (!img.PropertyIdList.Contains(PropertyTagExifDTOrig))
                        return null;

                    PropertyItem propItem = img.GetPropertyItem(PropertyTagExifDTOrig);
                    string dateStr = Encoding.ASCII.GetString(propItem.Value).Trim('\0');

                    // 형식: yyyy:MM:dd HH:mm:ss
                    if (DateTime.TryParseExact(
                        dateStr,
                        "yyyy:MM:dd HH:mm:ss",
                        null,
                        System.Globalization.DateTimeStyles.None,
                        out DateTime takenDate))
                    {
                        return takenDate;
                    }
                }
            }
            catch
            {
                // 이미지 아님 / EXIF 없음
            }

            return null;
        }

        private bool TryGetDateFromExif(string filePath, out string year, out string month)
        {
            year = null;
            month = null;

            try
            {
                using (var img = Image.FromFile(filePath))
                {
                    // EXIF DateTimeOriginal = 0x9003
                    const int DateTimeOriginalId = 0x9003;

                    if (!img.PropertyIdList.Contains(DateTimeOriginalId))
                        return false;

                    var prop = img.GetPropertyItem(DateTimeOriginalId);
                    string dateStr = Encoding.ASCII.GetString(prop.Value).Trim('\0');

                    // "yyyy:MM:dd HH:mm:ss"
                    DateTime dt;
                    if (!DateTime.TryParseExact(
                            dateStr,
                            "yyyy:MM:dd HH:mm:ss",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out dt))
                        return false;

                    year = dt.Year.ToString();
                    month = dt.Month.ToString("D2");
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }


        private string GetMediaCategory(string fileName)
        {
            string ext = Path.GetExtension(fileName).ToLowerInvariant();

            switch (ext)
            {
                // 이미지
                case ".jpg":
                case ".jpeg":
                case ".png":
                case ".bmp":
                case ".gif":
                case ".tiff":
                    return "Image";

                // 영상
                case ".mp4":
                case ".avi":
                case ".mov":
                case ".mkv":
                case ".wmv":
                    return "Video";

                default:
                    return "Other";
            }
        }


        public DateParseResult HasDate(string fileName, out string year, out string month)
        {
            year = null;
            month = null;

            var match = Regex.Match(fileName, @"\d{8}_\d{6}");
            if (!match.Success)
                return DateParseResult.None;

            DateTime date;
            if (DateTime.TryParseExact(
                    match.Value,
                    "yyyyMMdd_HHmmss",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out date))
            {
                year = date.Year.ToString();
                month = date.Month.ToString("D2"); // 01~12
                return DateParseResult.Year;
            }

            return DateParseResult.None;
        }


        private void SafeUpdateUI(Action action)
        {
            if (progressBar.InvokeRequired || lbProgress.InvokeRequired)
            {
                progressBar.Invoke(action);
            }
            else
            {
                action();
            }
        }

        private int SafeExit(string message, int result)
        {
            lstLogText(message, false);
            ControlToolStrip("STOP");
            SafeUpdateUI(() =>
            {
                tsStatusLabel.Text = "Stopped";
                lbProgress.Text = "중단됨";             
            });
            return result;
        }

        private void UpdateProgressLabel(int percent)
        {
            SafeUpdateUI(() => lbProgress.Text = $"{percent}%");
        }

        private void ControlToolStrip(string type)
        {
            switch(type)
            {
                case "START":
                    tsbOpenLogFolder.Enabled = false;
                    tsbStart.Enabled         = false;
                    tsbStop.Enabled          = true;
                    tsbExit.Enabled          = false;
                    tsbOpenINIFile.Enabled   = false;
                    tsStatusLabel.Text = "Processing..";
                    break;
                case "STOP":
                    tsbOpenLogFolder.Enabled = true;
                    tsbStart.Enabled = true;
                    tsbStop.Enabled = false;
                    tsbExit.Enabled = true;
                    tsbOpenINIFile.Enabled = true;
                    tsStatusLabel.Text = "Task Stopped";
                    break;
            }
        }

        #region [ Button - tsbStart_Click, tsbStop_Click, tsbConfig_Click, tsbSave_Click, tsbExit_Click ]

        private async void tsbStart_Click(object sender, EventArgs e)
        {
            _Work = true;
            ReadINI();
            ControlToolStrip("START");

            int result = await Task.Run(() =>
            ArrangeFileAsync(_FileExtension, _SourcePaths, _TargetPath)
            .GetAwaiter()
            .GetResult()
    );
            lstLogText($"[END____] ExitCode : {result}");            
        }        

        private void tsbStop_Click(object sender, EventArgs e)
        {
            _Work = false;
            ControlToolStrip("STOP");
        }

        private void tsbConfig_Click(object sender, EventArgs e)
        {
            OpenFolder(_Ini.IniFilePath);
        }

        private void tsbLog_Click(object sender, EventArgs e)
        {
            OpenFolder(_Log.LogFilePath);
        }

        private void tsbExit_Click(object sender, EventArgs e)
        {
            DialogResult result;
            result = MessageBox.Show("Terminate program?", "User confirm", MessageBoxButtons.YesNo);

            if (result == DialogResult.Yes)
            {
                Application.Exit();
            }
        }
        #endregion [ Button ]

        #region[File Handling]
        /// <summary>
        /// 폴더 열기
        /// </summary>
        /// <param name="strPath">폴더 경로</param>
        /// <returns>함수가 정상 동작했는지 여부</returns>
        public bool OpenFolder(string strPath)
        {
            try
            {
                Process.Start(strPath);

                return true;
            }
            catch (Exception ex)
            {
                lstLogText("[Error__] [Message] " + MethodBase.GetCurrentMethod().Name + " - " + ex.Message, true);
                return false;
            }
        }
        #endregion

        #region FrmLoad
        private void FrmMain_Load(object sender, EventArgs e)
        {
            // 닫기 버튼 비 활성화---------------------------------
            IntPtr hMenu = GetSystemMenu(this.Handle, false);
            int menuItemCount = GetMenuItemCount(hMenu);
            RemoveMenu(hMenu, menuItemCount - 1, MF_BYPOSITION);
            // ----------------------------------------------------

            // 폼 기본 속성값
            this.StartPosition = FormStartPosition.CenterScreen;                        // 시작 위치            

            // 로그 파일 생성
            _Log.CreateLogFile();
            _Ini.CreateIniFile();

            // 만약, INI 파일이 빈 파일이라면, 초기값 세팅하도록 함.
            bool writeAcess = false;
            using (var sr = new StreamReader(_Ini.IniFilePath))
            {
                if (string.IsNullOrEmpty(sr.ReadToEnd()))
                {
                    writeAcess = true;
                }
            }
            if (writeAcess)
            {
                WriteINI();
            }
        }

        #endregion

        #region [ Log - lstLogText ]

        private void lstLogText(string text, bool err = false)
        {
            try
            {
                _Log.LogMessage(text);
                if (err)
                    _LogErr.LogMessage(text);
                if (lstLog.Items.Count < 100)
                {
                    lstLog.Items.Add(System.DateTime.Now.ToString("[yyyy-MM-dd HH:mm:ss] : ") + text);
                    lstLog.SelectedIndex = lstLog.Items.Count - 1;
                }
                else
                {
                    lstLog.Items.RemoveAt(0);
                    lstLog.Items.Add(System.DateTime.Now.ToString("[yyyy-MM-dd HH:mm:ss] : ") + text);
                    lstLog.SelectedIndex = lstLog.Items.Count - 1;
                }
            }
            catch (Exception ex)
            {
                lstLogText("[Error__] [Message] " + MethodBase.GetCurrentMethod().Name + " - " + ex.Message, true);
            }
        }

        #endregion [ Log ]

        #region [ ini - Read]

        private void ReadINI()
        {
            try
            {
                _FileExtension = _Ini.GetIniValue("WorkInfo", "FileExtension", _Ini.IniFilePath);
                _SourcePaths = _Ini.GetIniValue("WorkInfo", "SourcePaths", _Ini.IniFilePath);
                _TargetPath = _Ini.GetIniValue("WorkInfo", "TargetPath", _Ini.IniFilePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "[Error__] [Message] " + MethodBase.GetCurrentMethod().Name);                
                lstLogText("[Error__] [Message] " + MethodBase.GetCurrentMethod().Name + " - " + ex.Message, true);
            }
        }

        private void WriteINI()
        {
            try
            {
                _Ini.SetIniValue("WorkInfo", "FileExtension", "*", _Ini.IniFilePath);
                _Ini.SetIniValue("WorkInfo", "SourcePaths", "", _Ini.IniFilePath);
                _Ini.SetIniValue("WorkInfo", "TargetPath", "", _Ini.IniFilePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "[Error__] [Message] " + MethodBase.GetCurrentMethod().Name);
                lstLogText("[Error__] [Message] " + MethodBase.GetCurrentMethod().Name + " - " + ex.Message, true);
            }
        }
        #endregion [ ini ]
    }
}
        

        
