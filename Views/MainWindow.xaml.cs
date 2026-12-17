
using System.Windows;
using System.Windows.Input;
using ReactiveUI;
using VoidCommand.Services;
using VoidCommand.ViewModels;

namespace VoidCommand.Views
{
    public partial class MainWindow : ReactiveWindow<MainViewModel>
    {
        private bool _isFullscreen;

        private Rect _previousBounds;
        private WindowStyle _previousWindowStyle;
        private WindowState _previousWindowState;

        void DrawStars()
        {
            var r = new System.Random(7);
            for (int i = 0; i < 540; i++)
            {
                double d = r.NextDouble() < 0.05 ? 3.5 : 0.6 + r.NextDouble() * 1.4;
                var star = new System.Windows.Shapes.Ellipse { Width = d, Height = d, Fill = System.Windows.Media.Brushes.White, Opacity = 0.25 + r.NextDouble() * 0.7 };
                System.Windows.Controls.Canvas.SetLeft(star, r.NextDouble() * 1428);
                System.Windows.Controls.Canvas.SetTop(star, r.NextDouble() * 672);
                Stars.Children.Add(star);
            }
        }

        public MainWindow()
        {
            InitializeComponent();
            DrawStars();
            ViewModel = new MainViewModel(new WpfSoundService());
            DataContext = ViewModel;
        }
        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            Close();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // F3 — закрыть игру
            if (e.Key == Key.F3)
            {
                e.Handled = true;
                Close();
                return;
            }

            // Alt + Enter — переключить полноэкранный режим
            bool isAltEnter =
                (e.Key == Key.System && e.SystemKey == Key.Enter) ||
                (e.Key == Key.Enter &&
                 Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));

            if (!isAltEnter)
                return;

            ToggleFullscreen();
            e.Handled = true;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            ToggleFullscreen();
        }

        private void ToggleFullscreen()
        {
            if (!_isFullscreen)
            {
                // Сохраняем текущее состояние окна
                _previousBounds = RestoreBounds;
                _previousWindowStyle = WindowStyle;
                _previousWindowState = WindowState;

                // Убираем рамку и разворачиваем окно
                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.None;
                WindowState = WindowState.Maximized;

                _isFullscreen = true;
            }
            else
            {
                // Сначала возвращаем обычное состояние окна
                WindowState = WindowState.Normal;
                WindowStyle = _previousWindowStyle;

                // Восстанавливаем прежние размеры и положение
                Left = _previousBounds.Left;
                Top = _previousBounds.Top;
                Width = _previousBounds.Width;
                Height = _previousBounds.Height;

                WindowState = _previousWindowState;

                _isFullscreen = false;
            }
        }
    }
}
