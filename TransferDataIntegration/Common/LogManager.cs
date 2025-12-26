using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PhotoArranger.Common
{
    public class LogManager
    {
        private string logFileName;
        private string logFilePath;
        private string logFileFullPath;
        private int logFileRetentionPeriod;

        /// <summary>Log 파일 이름</summary>
        public string LogFileName
        {
            get { return logFileName; }
            set { logFileName = value; }
        }

        /// <summary>Log 파일 경로</summary>
        public string LogFilePath
        {
            get { return logFilePath; }
            set { logFilePath = value; }
        }

        /// <summary>Log 파일 보존 기간</summary>
        public int LogFileRetentionPeriod
        {
            get { return logFileRetentionPeriod; }
            set { logFileRetentionPeriod = value; }
        }

        /// <summary>새로운 LogManager 개체 인스턴스를 초기화 합니다.</summary>
        public LogManager()
        {
            logFileName = Process.GetCurrentProcess().ProcessName;
            logFilePath = $"{AppDomain.CurrentDomain.BaseDirectory}log"; // AppDomain.CurrentDomain.BaseDirectory 값은 맨 마지막에 \ 를 포함하고 있음
            logFileRetentionPeriod = 30;
        }

        /// <summary>Log파일를 생성합니다.</summary>
        public void CreateLogFile()
        {
            if (!Directory.Exists(logFilePath))
            {
                Directory.CreateDirectory(logFilePath);
            }

            logFileFullPath = logFilePath + @"\" + DateTime.Now.ToString("yyyy-MM-dd") + "_" + logFileName + ".log";

            if (!File.Exists(logFileFullPath))
            {
                using (StreamWriter sw = File.CreateText(logFileFullPath)) { }
            }
        }

        public void DeleteLogFile()
        {
            try
            {
                if (Directory.Exists(logFilePath))
                {
                    foreach (string file in Directory.GetFiles(logFilePath, "*.log", SearchOption.TopDirectoryOnly))
                    {
                        FileInfo fi = new FileInfo(file);
                        DateTime logDate;
                        string fileName;
                        fileName = fi.Name;
                        logDate = Convert.ToDateTime(fileName.Substring(0, 10));
                        if (DateTime.Now.AddDays(-logFileRetentionPeriod).Date > logDate)
                        {
                            File.Delete(file);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogMessage(ex.Message);
            }
        }

        /// <summary>Log를 생성합니다.</summary>
        /// <param name="logMessage">Log Message</param>
        public void LogMessage(string logMessage)
        {
            using (StreamWriter sw = File.AppendText(logFileFullPath))
            {
                sw.Write(DateTime.Now.ToString("[yyyy-MM-dd HH:mm:ss] : "));
                sw.WriteLine(logMessage);
            }
        }
    }
}
