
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

        public MainWindow()
        {
            InitializeComponent();
            ViewModel = new MainViewModel(new WpfSoundService());
            DataContext = ViewModel;
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Проверяем сочетание Alt + Enter
            bool isAltEnter =
                (e.Key == Key.System && e.SystemKey == Key.Enter) ||
                (e.Key == Key.Enter &&
                 Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));

            if (!isAltEnter)
                return;

            ToggleFullscreen();

            // Не передаём нажатие другим обработчикам
            e.Handled = true;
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
