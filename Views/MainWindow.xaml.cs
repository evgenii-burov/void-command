// ============================================================================
//  VIEW (code-behind): минимум кода. Создаёт ViewModel, подставляет реализацию
//  звукового сервиса и связывает DataContext. Вся логика — во ViewModel.
// ============================================================================
using ReactiveUI;
using VoidCommand.Services;
using VoidCommand.ViewModels;

namespace VoidCommand.Views
{
    public partial class MainWindow : ReactiveWindow<MainViewModel>
    {
        public MainWindow()
        {
            InitializeComponent();
            ViewModel = new MainViewModel(new WpfSoundService());
            DataContext = ViewModel;
        }
    }
}
