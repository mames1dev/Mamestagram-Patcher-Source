using System.Windows;

namespace MamestagPatcher
{
    public partial class UpdateDialog : Window
    {
        public UpdateDialog(string newVersion, bool isJapanese)
        {
            InitializeComponent();

            if (isJapanese)
            {
                TitleText.Text   = "アップデートがあります";
                MessageText.Text = "v" + newVersion + " が利用可能です。\n今すぐアップデートしますか？";
                LaterBtn.Content  = "後で";
                UpdateBtn.Content = "今すぐ更新";
            }
            else
            {
                TitleText.Text   = "Update Available";
                MessageText.Text = "v" + newVersion + " is available.\nWould you like to update now?";
                LaterBtn.Content  = "Later";
                UpdateBtn.Content = "Update Now";
            }
        }

        private void Border_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
                DragMove();
        }

        private void Later_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Update_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
    }
}
