using System.Windows;

namespace WpfApp3
{
    public partial class BackgroundSettingsWindow : Window
    {
        public string BackgroundImagePath { get; private set; }

        public BackgroundSettingsWindow(string currentPath)
        {
            InitializeComponent();
            PathTextBox.Text = currentPath ?? "";
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Image Files|*.jpg;*.jpeg;*.png;*.bmp|All Files|*.*",
                Title = "Select Background Image"
            };

            if (dialog.ShowDialog() == true)
            {
                PathTextBox.Text = dialog.FileName;
            }
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            PathTextBox.Text = "";
        }

        private void OKButton_Click(object sender, RoutedEventArgs e)
        {
            BackgroundImagePath = PathTextBox.Text;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}