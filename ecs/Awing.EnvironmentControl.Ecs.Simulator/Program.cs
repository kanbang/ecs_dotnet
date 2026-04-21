using System.Windows.Forms;

namespace Awing.EnvironmentControl.Ecs.Simulator;

internal static class Program
{
    [STAThread]
    public static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
