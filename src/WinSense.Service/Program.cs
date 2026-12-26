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
    return;
}

ServiceBase.Run(new WinSenseService());
