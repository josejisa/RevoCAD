using System;
using System.Windows;
using System.Windows.Input;
using RevoCAD.Models;
using RevoCAD.Shared.UI;

namespace RevoCAD.UI
{
    public partial class AboutWindow : Window
    {
        public AboutWindow(AboutInfo aboutInfo)
        {
            InitializeComponent();
            ThemeService.Attach(this);
            DataContext = aboutInfo;
            BrandLogoService.Attach(this, LogoImage);
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        private void TopCloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
