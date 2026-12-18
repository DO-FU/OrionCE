using System.Windows;

namespace OrionCE.Views
{
    public partial class M3Dialog : Window
    {
        public M3Dialog(string title, string msg, string okTxt, string cancelTxt, bool showCancel)
        {
            InitializeComponent();
            Title = title;
            TitleTxt.Text = title;
            MsgTxt.Text = msg;
            OkBtn.Content = okTxt;
            CancelBtn.Content = cancelTxt;
            CancelBtn.Visibility = showCancel ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnOkClick(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        public static bool Confirm(Window? owner, string title, string msg, string okTxt = "Aceptar", string cancelTxt = "Cancelar")
        {
            var dlg = new M3Dialog(title, msg, okTxt, cancelTxt, true);
            if (owner != null && owner.IsLoaded) dlg.Owner = owner;
            return dlg.ShowDialog() == true;
        }

        public static void Alert(Window? owner, string title, string msg)
        {
            var dlg = new M3Dialog(title, msg, "Entendido", string.Empty, false);
            if (owner != null && owner.IsLoaded) dlg.Owner = owner;
            _ = dlg.ShowDialog();
        }

        public static string? Prompt(Window? owner, string title, string msg, string defVal = "")
        {
            var dlg = new M3Dialog(title, msg, "Aceptar", "Cancelar", true);
            dlg.InputBox.Visibility = Visibility.Visible;
            dlg.InputBox.Text = defVal;
            dlg.InputBox.SelectAll();
            _ = dlg.InputBox.Focus();
            if (owner != null && owner.IsLoaded) dlg.Owner = owner;
            return dlg.ShowDialog() == true ? dlg.InputBox.Text.Trim() : null;
        }
    }
}
