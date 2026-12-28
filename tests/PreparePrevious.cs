using System;
using MagickaFix.Build;

// Compiled against the previous installer in a separate test directory.
internal static class PreparePrevious
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Setup.Initialize();
            var tool = new Installer(args[0]);
            if (tool.Inspect() != InstallState.Clean) throw new Exception("Expected a clean test copy");
            tool.Execute("install");
            if (tool.Inspect() != InstallState.Current) throw new Exception("Previous installation failed");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
