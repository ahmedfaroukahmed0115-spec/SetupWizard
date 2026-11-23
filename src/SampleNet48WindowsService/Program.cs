using System;
using System.Linq;
using System.ServiceProcess;
using System.Threading;

namespace SampleNet48WindowsService
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            var runOnce = args.Any(a => string.Equals(a, "--run-once", StringComparison.OrdinalIgnoreCase));
            var runConsole = Environment.UserInteractive ||
                             args.Any(a => string.Equals(a, "--console", StringComparison.OrdinalIgnoreCase));

            if (runOnce)
            {
                using (var service = new DatabaseMonitorService(isInteractive: true))
                {
                    service.ExecuteSingleCycle();
                }

                return 0;
            }

            if (runConsole)
            {
                using (var service = new DatabaseMonitorService(isInteractive: true))
                using (var stopEvent = new ManualResetEventSlim(false))
                {
                    Console.CancelKeyPress += (_, e) =>
                    {
                        e.Cancel = true;
                        stopEvent.Set();
                    };

                    service.StartInteractive(args);
                    Console.WriteLine("Running in interactive console mode. Press Ctrl+C to stop...");
                    stopEvent.Wait();
                    service.StopInteractive();
                }

                return 0;
            }

            ServiceBase.Run(new ServiceBase[]
            {
                new DatabaseMonitorService(isInteractive: false)
            });

            return 0;
        }
    }
}
