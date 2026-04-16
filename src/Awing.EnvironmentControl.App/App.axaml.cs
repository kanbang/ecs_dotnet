using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Awing.EnvironmentControl.App.Views;
using System.Text;

namespace Awing.EnvironmentControl.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                desktop.MainWindow = new MainWindow();
            }
            catch (Exception ex)
            {
                var logPath = Path.Combine(AppContext.BaseDirectory, "startup-error.log");
                File.WriteAllText(logPath, ex.ToString(), Encoding.UTF8);

                desktop.MainWindow = new Window
                {
                    Title = "Startup Error",
                    Width = 1100,
                    Height = 700,
                    Content = new TextBox
                    {
                        IsReadOnly = true,
                        AcceptsReturn = true,
                        TextWrapping = TextWrapping.Wrap,
                        Text = $"Application startup failed.{Environment.NewLine}{Environment.NewLine}Log: {logPath}{Environment.NewLine}{Environment.NewLine}{ex}"
                    }
                };
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
