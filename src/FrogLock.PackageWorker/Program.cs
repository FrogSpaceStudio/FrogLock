using System.Globalization;

CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

if (!FrogLock.PackageWorker.InitialToken.DropIfAsked())
{
    return 3;
}

return FrogLock.PackageWorker.WorkerHost.Run(Console.OpenStandardInput(), Console.OpenStandardOutput());
