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

// The Start menu entry. Runs as the normal user and only talks to the service.
if (args is ["--control"])
{
    ControlBox.Show();
    return;
}

ServiceBase.Run(new WinSenseService());
