using System.Windows;
using System.Windows.Input;

namespace LANLauncher;

public partial class ProfileGateWindow : Window
{
    private readonly LauncherSettings _settings;
    private readonly List<ProfileRecord> _profiles = ProfileStore.Load();

    public string SelectedProfile { get; private set; } = "Player";

    public ProfileGateWindow(LauncherSettings settings)
    {
        _settings = settings;
        InitializeComponent();

        if (_profiles.Count == 0)
        {
            HeadingText.Text = "Создай свой профиль";
            EnterButton.Content = "Создать профиль";
        }
        else
        {
            NameBox.Text = _profiles[0].Name;
        }
        Loaded += (_, _) => (NameBox.Text.Length > 0 ? (UIElement)PasswordBox : NameBox).Focus();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowEffects.Apply(this, _settings.Blur, ThemeCatalog.FindVariation(_settings.Variation).WindowRadius);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not (System.Windows.Controls.TextBox or System.Windows.Controls.PasswordBox))
            DragMove();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { EnterOrCreate(false); e.Handled = true; }
        else if (e.Key == Key.Escape) { Close_Click(sender, e); e.Handled = true; }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Enter_Click(object sender, RoutedEventArgs e) => EnterOrCreate(false);

    private void Create_Click(object sender, RoutedEventArgs e) => EnterOrCreate(true);

    private void Guest_Click(object sender, RoutedEventArgs e)
    {
        SelectedProfile = "Guest";
        DialogResult = true;
        Close();
    }

    private void EnterOrCreate(bool forceCreate)
    {
        var name = NameBox.Text.Trim();
        var password = PasswordBox.Password;

        if (name.Length < 2) { StatusText.Text = "Имя должно содержать хотя бы 2 символа."; return; }
        if (password.Length < 4) { StatusText.Text = "Пароль должен содержать хотя бы 4 символа."; return; }

        var existing = _profiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (forceCreate || existing == null)
        {
            if (existing != null) { StatusText.Text = "Профиль с таким именем уже существует."; return; }

            _profiles.Add(new ProfileRecord { Name = name, PasswordHash = ProfileStore.Hash(password) });
            try
            {
                ProfileStore.Save(_profiles);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Не удалось сохранить профиль: " + ex.Message;
                return;
            }
            SelectedProfile = name;
            DialogResult = true;
            Close();
            return;
        }

        if (existing.PasswordHash != ProfileStore.Hash(password))
        {
            StatusText.Text = "Неверный пароль.";
            return;
        }

        SelectedProfile = existing.Name;
        DialogResult = true;
        Close();
    }
}
