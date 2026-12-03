using System;
using static LabMon.Locale;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static LabMon.Ui;

namespace LabMon
{
    sealed class ProfileDialog : Window
    {
        public Server Result { get; private set; }
        public bool Deleted { get; private set; }
        readonly TextBox name = new TextBox { MaxLength = 96 }, address = new TextBox { MaxLength = 2048 };
        readonly PasswordBox token = new PasswordBox { MaxLength = 2048 };
        readonly TextBox ssh = new TextBox { MaxLength = 254 };
        readonly CheckBox auth = Check("needsToken"), remember = Check("remember"), legacy = Check("legacy");
        readonly TextBlock error = Text("", 13, "Danger");
        static CheckBox Check(string key)
        {
            var label = Caption(key);
            label.TextWrapping = TextWrapping.Wrap;
            var box = new CheckBox { Content = label };
            Bind(box, AutomationProperties.NameProperty, key);
            return box;
        }
        public ProfileDialog(Window owner, Server source, IEnumerable<Server> profiles)
        {
            SetResourceReference(StyleProperty, typeof(Window));
            Owner = owner;
            Language = owner.Language;
            Title = source == null ? T("addServer") : T("settings");
            Width = Math.Min(450, SystemParameters.WorkArea.Width);
            SizeToContent = SizeToContent.Height;
            MaxHeight = SystemParameters.WorkArea.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            MainForm.TitleBar(this);
            AutomationProperties.SetName(name, T("displayName"));
            AutomationProperties.SetName(address, T("address"));
            AutomationProperties.SetName(token, T("token"));
            token.ToolTip = T("verifyHint");
            AutomationProperties.SetName(ssh, T("ssh"));
            var p = new StackPanel { Margin = new Thickness(25, 18, 25, 22) };
            Content = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            p.Children.Add(Row(Icon("server", 22, "Accent"), Text(Title, 22, "Ink", true).Gap(10)).Gap(0, 0, 0, 12));
            p.Children.Add(Caption("displayName", 13, "Sub", true).Gap(0, 3, 0, 4));
            p.Children.Add(name);
            var local = Check("watchLocal");
            local.IsChecked = source?.IsLocal == true;
            p.Children.Add(local.Gap(0, 12, 0, 2));
            var remote = new StackPanel { Visibility = local.IsChecked == true ? Visibility.Collapsed : Visibility.Visible };
            p.Children.Add(remote);
            local.Checked += (_, __) => remote.Visibility = Visibility.Collapsed;
            local.Unchecked += (_, __) => remote.Visibility = Visibility.Visible;
            remote.Children.Add(Caption("address", 13, "Sub", true).Gap(0, 12, 0, 4));
            remote.Children.Add(address);
            remote.Children.Add(Text(T("exampleAddress", "http://127.0.0.1:8787"), 12, "Muted").Gap(0, 3));
            remote.Children.Add(auth.Gap(0, 15, 0, 6));
            var fields = new StackPanel();
            remote.Children.Add(fields);
            fields.Children.Add(Caption("token", 13, "Sub", true).Gap(0, 3, 0, 4));
            fields.Children.Add(token);
            fields.Children.Add(remember.Gap(0, 10, 0, 4));
            fields.Children.Add(legacy.Gap(0, 4, 0, 4));
            var sshLabel = Caption("sshOptional", 13, "Sub", true);
            sshLabel.TextWrapping = TextWrapping.Wrap;
            remote.Children.Add(sshLabel.Gap(0, 12, 0, 4));
            remote.Children.Add(ssh);
            ssh.Text = source?.SshTarget ?? "";
            error.TextWrapping = TextWrapping.Wrap;
            error.Visibility = Visibility.Collapsed;
            p.Children.Add(error.Gap(0, 8));
            var cancel = Button("cancel", () => DialogResult = false);
            cancel.IsCancel = true;
            var save = Button("save", () =>
            {
                try
                {
                    var s = Server.Create(name.Text, local.IsChecked == true ? Server.LocalAddress : address.Text, auth.IsChecked == true);
                    if (profiles.Any(other => other != source && string.Equals(other.Address, s.Address, StringComparison.OrdinalIgnoreCase)))
                        throw new FormatException(T("duplicateAddress"));
                    s.Legacy = s.RequireToken && legacy.IsChecked == true;
                    if (!s.IsLocal)
                    {
                        s.SshTarget = Server.ValidateSsh(ssh.Text);
                        s.SetLogin(token.Password, remember.IsChecked == true, source);
                    }
                    Result = s;
                    DialogResult = true;
                }
                catch (Exception ex) when (ex is FormatException || ex is CryptographicException)
                { error.Text = ex.Message; error.Visibility = Visibility.Visible; }
            }, null, "Accent", "OnAccent");
            save.IsDefault = true;
            var del = Button("delete", () =>
            {
                if (MessageBox.Show(this, T("confirmDelete", source.DisplayName), T("delete"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                { Deleted = true; DialogResult = true; }
            }, null, null, "Danger");
            del.Visibility = source == null ? Visibility.Collapsed : Visibility.Visible;
            del.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(Pair(del, Row(cancel, save.Gap(7))).Gap(0, 17));
            auth.Checked += (_, __) => fields.Visibility = Visibility.Visible;
            auth.Unchecked += (_, __) => fields.Visibility = Visibility.Collapsed;
            auth.IsChecked = source?.RequireToken ?? true;
            fields.Visibility = auth.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            name.Text = source?.HasDefaultName == true ? "" : source?.Name ?? "";
            address.Text = source?.IsLocal == true ? "" : source?.Address ?? "";
            token.Password = source?.Token ?? "";
            if (source != null && !source.IsLocal)
            {
                bool inheritedToken = token.Password.Length > 0, inheritedSsh = ssh.Text.Length > 0;
                token.PasswordChanged += (_, __) => inheritedToken = false;
                ssh.TextChanged += (_, __) => inheritedSsh = false;
                address.TextChanged += (_, __) => {
                    if (!Uri.TryCreate(address.Text.Trim(), UriKind.Absolute, out var uri) ||
                        (uri.Scheme != "http" && uri.Scheme != "https") ||
                        string.Equals(uri.GetLeftPart(UriPartial.Authority), source.Address, StringComparison.OrdinalIgnoreCase)) return;
                    if (inheritedToken) token.Clear();
                    if (inheritedSsh) ssh.Clear();
                };
            }
            remember.IsChecked = source?.Remember == true || source?.RememberAfterLogin == true;
            remember.ToolTip = T("rememberHint");
            legacy.IsChecked = source?.Legacy ?? false;
            Loaded += (_, __) => Keyboard.Focus(name);
        }
    }
}
