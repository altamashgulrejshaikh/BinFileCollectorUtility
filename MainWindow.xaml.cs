using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BinFileCollectorPro.ViewModels;

namespace BinFileCollectorPro
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            
            // Set the DataContext to our ViewModel
            DataContext = new MainViewModel();
        }

        // Custom title bar dragging implementation
        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                this.DragMove();
            }
        }

        // Minimize window
        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            this.WindowState = WindowState.Minimized;
        }

        // Close window (runs VM exit logic)
        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel vm)
            {
                vm.ExitCommand.Execute(null);
            }
            else
            {
                this.Close();
            }
        }

        // Drag over dropzone
        private void DropBorder_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files.Length > 0 && Directory.Exists(files[0]))
                {
                    e.Effects = DragDropEffects.Copy;
                    e.Handled = true;
                    return;
                }
            }
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        // Drop folder on dropzone
        private void DropBorder_Drop(object sender, DragEventArgs e)
        {
            ResetDropBorderVisuals();
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files.Length > 0 && Directory.Exists(files[0]))
                {
                    if (DataContext is MainViewModel vm)
                    {
                        vm.SourcePath = files[0];
                    }
                }
            }
        }

        private void DropBorder_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files.Length > 0 && Directory.Exists(files[0]))
                {
                    DropBorder.Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF2, 0xFF)); // Soft Indigo glow
                    DropBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0x4F, 0x46, 0xE5)); // Indigo accent border
                }
            }
        }

        private void DropBorder_DragLeave(object sender, DragEventArgs e)
        {
            ResetDropBorderVisuals();
        }

        private void ResetDropBorderVisuals()
        {
            DropBorder.Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)); // Default Slate 50
            DropBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)); // Default Slate 300
        }
    }
}