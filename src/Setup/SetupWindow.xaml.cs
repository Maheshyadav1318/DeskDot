using System;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace DeskDot.Setup;

public partial class SetupWindow : Window
{
    private readonly InstallEngine _engine;
    private readonly SetupCliOptions _options;
    private SetupMode _currentMode;
    private bool _isBusy;
    private bool _isCompleted;

    public SetupWindow(InstallEngine engine, SetupCliOptions options)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _currentMode = options.Mode;

        InitializeComponent();
        InitializeViewState();
    }

    private void InitializeViewState()
    {
        ExistingInstallInfo existing = _engine.DetectExistingInstall();
        string initialDir = !string.IsNullOrWhiteSpace(_options.InstallDirectory)
            ? Path.GetFullPath(_options.InstallDirectory)
            : existing.InstallDirectory;

        InstallPathBox.Text = initialDir;
        DesktopShortcutCheck.IsChecked = _options.CreateDesktopShortcut;
        StartWithWindowsCheck.IsChecked = _options.StartWithWindows || existing.IsStartupEnabled;
        LaunchAfterInstallCheck.IsChecked = _options.LaunchAfterInstall;
        PurgeUserDataCheck.IsChecked = _options.PurgeUserData;

        ApplyModeUi(existing);
    }

    private void ApplyModeUi(ExistingInstallInfo existing)
    {
        if (_currentMode == SetupMode.Uninstall)
        {
            Title = "Uninstall DeskDot";
            TitleText.Text = "Uninstall DeskDot";
            SubtitleText.Text = "Remove DeskDot, shortcuts, and Windows app registration cleanly.";
            InstallPanel.Visibility = Visibility.Collapsed;
            UninstallPanel.Visibility = Visibility.Visible;
            UninstallPathText.Text = $"Installed folder: {InstallPathBox.Text}";
            SwitchToUninstallButton.Visibility = Visibility.Collapsed;
            PrimaryActionButton.Content = "Uninstall";
            StatusText.Text = "Ready to uninstall DeskDot.";
            return;
        }

        Title = $"DeskDot Setup v{_engine.EnvironmentConfig.AppVersion}";
        InstallPanel.Visibility = Visibility.Visible;
        UninstallPanel.Visibility = Visibility.Collapsed;

        if (existing.IsInstalled)
        {
            string versionLabel = string.IsNullOrWhiteSpace(existing.InstalledVersion)
                ? "existing version"
                : $"v{existing.InstalledVersion}";
            TitleText.Text = $"Update DeskDot ({_engine.EnvironmentConfig.AppVersion})";
            PrimaryActionButton.Content = "Update";
            ExistingInstallBanner.Text = $"Detected {versionLabel} at {existing.InstallDirectory}. Settings and user data will be preserved.";
            ExistingInstallBanner.Visibility = Visibility.Visible;
            SwitchToUninstallButton.Visibility = Visibility.Visible;
            StatusText.Text = "Ready to update DeskDot.";
        }
        else
        {
            TitleText.Text = $"Install DeskDot v{_engine.EnvironmentConfig.AppVersion}";
            PrimaryActionButton.Content = "Install";
            ExistingInstallBanner.Visibility = Visibility.Collapsed;
            SwitchToUninstallButton.Visibility = Visibility.Collapsed;
            StatusText.Text = "Ready to install DeskDot.";
        }
    }

    private void OnBrowseClicked(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        OpenFolderDialog dialog = new()
        {
            Title = "Select DeskDot installation folder",
            Multiselect = false,
            InitialDirectory = Directory.Exists(InstallPathBox.Text)
                ? InstallPathBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            InstallPathBox.Text = dialog.FolderName;
        }
    }

    private void OnSwitchToUninstallClicked(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        _currentMode = SetupMode.Uninstall;
        ApplyModeUi(_engine.DetectExistingInstall());
    }

    private void OnCancelClicked(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        Close();
    }

    private async void OnPrimaryActionClicked(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        if (_isCompleted)
        {
            Close();
            return;
        }

        SetBusyState(true);
        Progress<InstallProgress> progress = new(p =>
        {
            SetupProgressBar.Value = p.Percent;
            StatusText.Text = p.StatusMessage;
        });

        try
        {
            InstallResult result;
            if (_currentMode == SetupMode.Uninstall)
            {
                result = await _engine.UninstallAsync(
                    new UninstallRequest(
                        InstallPathBox.Text,
                        PurgeUserDataCheck.IsChecked == true),
                    progress).ConfigureAwait(true);
            }
            else
            {
                result = await _engine.InstallAsync(
                    new InstallRequest(
                        InstallPathBox.Text,
                        DesktopShortcutCheck.IsChecked == true,
                        StartWithWindowsCheck.IsChecked == true,
                        LaunchAfterInstallCheck.IsChecked == true),
                    progress).ConfigureAwait(true);
            }

            if (result.Succeeded)
            {
                _isCompleted = true;
                SetupProgressBar.Value = 100;
                StatusText.Text = result.Message;
                PrimaryActionButton.Content = "Finish";
                CancelButton.Visibility = Visibility.Collapsed;
                SwitchToUninstallButton.Visibility = Visibility.Collapsed;
                SetBusyState(false, allowEditingAfterCompletion: false);
            }
            else
            {
                StatusText.Text = result.Message;
                SetBusyState(false, allowEditingAfterCompletion: true);
                MessageBox.Show(this, result.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            SetBusyState(false, allowEditingAfterCompletion: true);
            MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetBusyState(bool busy, bool allowEditingAfterCompletion = false)
    {
        _isBusy = busy;
        PrimaryActionButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        SwitchToUninstallButton.IsEnabled = !busy;

        bool enableInputs = !busy && !_isCompleted && (allowEditingAfterCompletion || !busy);
        InstallPathBox.IsEnabled = enableInputs;
        BrowseButton.IsEnabled = enableInputs;
        DesktopShortcutCheck.IsEnabled = enableInputs;
        StartWithWindowsCheck.IsEnabled = enableInputs;
        LaunchAfterInstallCheck.IsEnabled = enableInputs;
        PurgeUserDataCheck.IsEnabled = enableInputs;
    }
}
