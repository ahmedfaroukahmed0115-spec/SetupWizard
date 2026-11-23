using System.ComponentModel;
using System.Configuration.Install;
using System.ServiceProcess;

namespace SampleNet48WindowsService
{
    [RunInstaller(true)]
    public class ProjectInstaller : Installer
    {
        public ProjectInstaller()
        {
            var processInstaller = new ServiceProcessInstaller
            {
                Account = ServiceAccount.LocalSystem
            };

            var serviceInstaller = new ServiceInstaller
            {
                ServiceName = DatabaseMonitorService.DefaultServiceName,
                DisplayName = "Sample .NET 4.8 Database Monitor Service",
                Description = "Periodically connects to SQL Server and logs service heartbeat events.",
                StartType = ServiceStartMode.Automatic
            };

            Installers.Add(processInstaller);
            Installers.Add(serviceInstaller);
        }
    }
}
