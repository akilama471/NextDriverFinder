using System;
using System.Collections.Generic;
using System.Linq;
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

        public AddSoftwareDialog(string repositoryRoot, SoftwareIndexService indexService, SoftwarePackage existingToEdit = null)
        {
            InitializeComponent();
            _repositoryRoot = repositoryRoot;
            _indexService = indexService;

            if (existingToEdit != null)
            {
                _inspected = existingToEdit;
                Title = "Edit Software Program";
                HeaderText.Text = "Edit Program Record in software.sqlite";
                BrowseBtn.IsEnabled = false;
                PopulateFieldsFromPackage(existingToEdit);
                SaveBtn.IsEnabled = true;
            }
            else
            {
                ChkAnyOs.IsChecked = true;
            }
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
            PopulateFieldsFromPackage(_inspected);
            SaveBtn.IsEnabled = true;
        }

        private void PopulateFieldsFromPackage(SoftwarePackage pkg)
        {
            PathBox.Text = pkg.PackagePath;
            NameBox.Text = pkg.Name;
            ArgsBox.Text = pkg.ProposedArgs;
            MetaText.Text = $"Publisher: {pkg.Publisher} | Version: {pkg.Version} | Signature: {pkg.SignatureDisplay}";

            foreach (ComboBoxItem item in CategoryBox.Items)
            {
                if (string.Equals(item.Content?.ToString(), pkg.Category, StringComparison.OrdinalIgnoreCase))
                {
                    CategoryBox.SelectedItem = item;
                    break;
                }
            }

            var osSet = new HashSet<string>(pkg.SupportedOs ?? new List<string> { "Any OS" }, StringComparer.OrdinalIgnoreCase);
            ChkAnyOs.IsChecked = osSet.Contains("Any OS");
            ChkWin7.IsChecked = osSet.Contains("Windows 7");
            ChkWin8.IsChecked = osSet.Contains("Windows 8/8.1");
            ChkWin10.IsChecked = osSet.Contains("Windows 10");
            ChkWin11.IsChecked = osSet.Contains("Windows 11");
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_inspected == null) return;
            _inspected.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? _inspected.FileName : NameBox.Text.Trim();
            _inspected.ProposedArgs = ArgsBox.Text?.Trim() ?? string.Empty;
            _inspected.IsSilentMode = !string.IsNullOrEmpty(_inspected.ProposedArgs);
            if (CategoryBox.SelectedItem is ComboBoxItem cbi && cbi.Content != null)
                _inspected.Category = cbi.Content.ToString();

            var selectedOs = new List<string>();
            if (ChkAnyOs.IsChecked == true) selectedOs.Add("Any OS");
            if (ChkWin7.IsChecked == true) selectedOs.Add("Windows 7");
            if (ChkWin8.IsChecked == true) selectedOs.Add("Windows 8/8.1");
            if (ChkWin10.IsChecked == true) selectedOs.Add("Windows 10");
            if (ChkWin11.IsChecked == true) selectedOs.Add("Windows 11");
            if (selectedOs.Count == 0) selectedOs.Add("Any OS");
            _inspected.SupportedOs = selectedOs;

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
