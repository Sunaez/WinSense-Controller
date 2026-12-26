using System.ServiceProcess;
using WinSense.Service;

// "--console <folder>" runs the same code in a window, for development. Windows starts the service without arguments.
if (args is ["--console", var folder])
{
    var host = new ServiceHost(Directory.CreateDirectory(folder).FullName, []);
    host.Start();
    Console.WriteLine("Running. Press Enter to stop.");
    Console.ReadLine();
    host.Stop();
    return 0;
}

// Started by the app with a UAC prompt, for the only two things it can't do as a normal user.
if (args is ["--start-service"]) return Repair.StartService();
if (args is ["--repair-driver"]) return Repair.InstallDriver();

// It uses almost no processor time, so going first costs others nothing and keeps input quick at boot and in games.
try { using var self = System.Diagnostics.Process.GetCurrentProcess(); self.PriorityClass = System.Diagnostics.ProcessPriorityClass.High; }
catch (System.ComponentModel.Win32Exception) { }

ServiceBase.Run(new WinSenseService());
return 0;
