using System.Windows;

namespace NextDriverFinder.Views
{
    public partial class ConfirmationDialog : Window
    {
        public ConfirmationDialog(string title, string subtitle, string details, string confirmButtonText = "Confirm & Proceed")
        {
            InitializeComponent();
            Title = title;
            TitleText.Text = title;
            SubtitleText.Text = subtitle;
            DetailsText.Text = details;
            ConfirmBtn.Content = confirmButtonText;
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
