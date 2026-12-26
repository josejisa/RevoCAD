using System;
using System.Windows;
using System.Windows.Input;
using RevoCAD.Shared.UI;

namespace RevoCAD.UI
{
    public partial class DimPrefixSuffixAboutWindow : Window
    {
        public DimPrefixSuffixAboutWindow()
        {
            InitializeComponent();
            ThemeService.Attach(this);
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
