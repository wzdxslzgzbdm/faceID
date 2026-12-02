using System.Windows;

namespace LockFace;

public partial class PasswordSetupDialog : Window
{
    public string Password { get; private set; } = "";

    public PasswordSetupDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => Pwd1.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var a = Pwd1.Password;
        var b = Pwd2.Password;

        if (a.Length < 4)
        {
            ErrorText.Text = "密码至少 4 位";
            return;
        }

        if (a != b)
        {
            ErrorText.Text = "两次输入不一致";
            return;
        }

        Password = a;
        DialogResult = true;
        Close();
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
