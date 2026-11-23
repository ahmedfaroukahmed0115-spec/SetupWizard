using System;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Threading;
using System.Timers;

namespace SampleNet48WindowsService
{
    public sealed class DatabaseMonitorService : ServiceBase
    {
        public const string DefaultServiceName = "SampleNet48WindowsService";

        private readonly DatabaseRepository _repository;
        private readonly int _pollIntervalSeconds;
        private readonly bool _autoCreateDatabase;
        private readonly bool _isInteractive;
        private System.Timers.Timer _timer;
        private int _isExecuting;

        public DatabaseMonitorService(bool isInteractive = false)
        {
            ServiceName = DefaultServiceName;
            CanStop = true;
            CanPauseAndContinue = false;
            AutoLog = true;

            _isInteractive = isInteractive;

            var connStr = ConfigurationManager.ConnectionStrings["DefaultConnection"]?.ConnectionString;
            if (string.IsNullOrWhiteSpace(connStr))
                throw new ConfigurationErrorsException("Missing 'DefaultConnection' in App.config.");

            _repository = new DatabaseRepository(connStr);

            if (!int.TryParse(ConfigurationManager.AppSettings["PollIntervalSeconds"], out _pollIntervalSeconds) || _pollIntervalSeconds < 1)
                _pollIntervalSeconds = 10;

            if (!bool.TryParse(ConfigurationManager.AppSettings["AutoCreateDatabase"], out _autoCreateDatabase))
                _autoCreateDatabase = true;
        }

        public void StartInteractive(string[] args)
        {
            OnStart(args);
        }

        public void StopInteractive()
        {
            OnStop();
        }

        public void ExecuteSingleCycle()
        {
            InitializeDatabase();
            RunHeartbeatWork();
        }

        protected override void OnStart(string[] args)
        {
            WriteLocalLog($"Starting {ServiceName} (PollIntervalSeconds={_pollIntervalSeconds})...");

            try
            {
                InitializeDatabase();
                _repository.InsertLog("INFO", $"{ServiceName} started.");
            }
            catch (Exception ex)
            {
                WriteLocalLog($"Startup database error: {ex.Message}", isError: true);
            }

            _timer = new System.Timers.Timer(_pollIntervalSeconds * 1000.0)
            {
                AutoReset = false
            };
            _timer.Elapsed += OnTimerElapsed;
            _timer.Start();
        }

        protected override void OnStop()
        {
            WriteLocalLog($"Stopping {ServiceName}...");

            if (_timer != null)
            {
                _timer.Stop();
                _timer.Elapsed -= OnTimerElapsed;
                _timer.Dispose();
                _timer = null;
            }

            try
            {
                _repository.InsertLog("INFO", $"{ServiceName} stopped.");
            }
            catch (Exception ex)
            {
                WriteLocalLog($"Shutdown database error: {ex.Message}", isError: true);
            }
        }

        private void OnTimerElapsed(object sender, ElapsedEventArgs e)
        {
            if (Interlocked.Exchange(ref _isExecuting, 1) == 1)
                return;

            try
            {
                RunHeartbeatWork();
            }
            catch (Exception ex)
            {
                WriteLocalLog($"Database poll failed: {ex.Message}", isError: true);
            }
            finally
            {
                Interlocked.Exchange(ref _isExecuting, 0);

                var timer = _timer;
                if (timer != null)
                {
                    try
                    {
                        timer.Start();
                    }
                    catch (ObjectDisposedException)
                    {
                        // Service is stopping.
                    }
                }
            }
        }

        private void InitializeDatabase()
        {
            if (_autoCreateDatabase)
            {
                _repository.EnsureDatabaseAndSchema();
            }
        }

        private void RunHeartbeatWork()
        {
            _repository.InsertLog("INFO", "Service heartbeat check succeeded.");
            var totalRows = _repository.GetLogCount();
            WriteLocalLog($"Heartbeat written to SQL Server. Total ServiceLogs rows: {totalRows}");
        }

        private void WriteLocalLog(string message, bool isError = false)
        {
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {(isError ? "ERROR" : "INFO")} {message}";

            if (_isInteractive)
            {
                if (isError)
                    Console.Error.WriteLine(line);
                else
                    Console.WriteLine(line);
            }

            try
            {
                var logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
                Directory.CreateDirectory(logDir);
                var logPath = Path.Combine(logDir, "service.log");
                File.AppendAllText(logPath, line + Environment.NewLine);
            }
            catch
            {
                // Ignore local file fallback errors.
            }

            if (!_isInteractive && isError)
            {
                try
                {
                    EventLog.WriteEntry(ServiceName, message, EventLogEntryType.Error);
                }
                catch
                {
                    // Ignore Event Log permission errors when source isn't registered.
                }
            }
        }
    }
}
