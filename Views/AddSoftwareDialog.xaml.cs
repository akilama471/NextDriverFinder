using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using NextDriverFinder.Models;
using NextDriverFinder.Services;

namespace NextDriverFinder.Views
{
    public partial class AddSoftwareDialog : Window
    {
        private readonly string _repositoryRoot;
        private readonly SoftwareIndexService _indexService;
        private SoftwarePackage _inspected;

        public SoftwarePackage ResultPackage => _inspected;

        public AddSoftwareDialog(string repositoryRoot, SoftwareIndexService indexService)
        {
            InitializeComponent();
            _repositoryRoot = repositoryRoot;
            _indexService = indexService;
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            string programsDir = _indexService.GetProgramsDirectory(_repositoryRoot);
            var dlg = new OpenFileDialog
            {
                Title = "Select Program (*.exe, *.msi) inside programs directory",
                InitialDirectory = System.IO.Directory.Exists(programsDir) ? programsDir : _repositoryRoot,
                Filter = "Program Installers (*.exe;*.msi)|*.exe;*.msi"
            };
            if (dlg.ShowDialog() != true) return;

            if (!_indexService.IsInsideProgramsDirectory(_repositoryRoot, dlg.FileName))
            {
                MessageBox.Show(
                    "Only .exe or .msi files located inside the 'programs' directory can be added.",
                    "Invalid Directory",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _inspected = _indexService.InspectProgramFile(dlg.FileName);
            PathBox.Text = _inspected.PackagePath;
            NameBox.Text = _inspected.Name;
            ArgsBox.Text = _inspected.ProposedArgs;
            MetaText.Text = $"Publisher: {_inspected.Publisher} | Version: {_inspected.Version} | Signature: {_inspected.SignatureDisplay}";
            SaveBtn.IsEnabled = true;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_inspected == null) return;
            _inspected.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? _inspected.FileName : NameBox.Text.Trim();
            _inspected.ProposedArgs = ArgsBox.Text?.Trim() ?? string.Empty;
            _inspected.IsSilentMode = !string.IsNullOrEmpty(_inspected.ProposedArgs);
            if (CategoryBox.SelectedItem is ComboBoxItem cbi && cbi.Content != null)
                _inspected.Category = cbi.Content.ToString();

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
