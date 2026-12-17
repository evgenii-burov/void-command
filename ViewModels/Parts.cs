// ============================================================================
//  VIEWMODELS: небольшие модели представления (клетка, корабль, оружие и т.д.).
//  Все изменяемые свойства — ReactiveUI (RaiseAndSetIfChanged), поэтому View
//  обновляется автоматически через привязки XAML.
// ============================================================================
using System;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using ReactiveUI;
using VoidCommand.Models;

namespace VoidCommand.ViewModels
{
    /// <summary>Вид клетки: определяет подсветку на поле боя.</summary>
    public enum CellKind { Empty, Forced, Option, Selected }

    /// <summary>Цвета секторов обстрела по борту (общие для поля и кнопок орудий).</summary>
    public static class ArcColors
    {
        public static string Stroke(Arc a) => a switch
        {
            Arc.Prow => "#FF5A4A",
            Arc.Port => "#FFB02E",
            Arc.Starboard => "#3FC8FF",
            _ => "#B07CFF",
        };
        public static string Fill(Arc a) => a switch
        {
            Arc.Prow => "#33FF5A4A",
            Arc.Port => "#30FFB02E",
            Arc.Starboard => "#303FC8FF",
            _ => "#30B07CFF",
        };
    }

    /// <summary>Геометрия кораблей на поле в пикселях (общая для корабля и «призрака»).</summary>
    public static class Geo
    {
        public static double CenterPxX(int x, int heading, int length) => (x - Dir.VX(heading) * (length - 1) / 2.0 + 0.5) * MainViewModel.CellSize;
        public static double CenterPxY(int y, int heading, int length) => (y - Dir.VY(heading) * (length - 1) / 2.0 + 0.5) * MainViewModel.CellSize;
        public static double IconWidth(bool flagship) => MainViewModel.CellSize * (flagship ? 0.92 : 0.74);
        public static double IconHeight(int length) => MainViewModel.CellSize * length;
    }

    public sealed class CellViewModel : ReactiveObject
    {
        public int X { get; }
        public int Y { get; }
        public CellViewModel(int x, int y) { X = x; Y = y; }

        CellKind _kind;
        public CellKind Kind { get => _kind; set => this.RaiseAndSetIfChanged(ref _kind, value); }
    }

    public sealed class ShipViewModel : ReactiveObject
    {
        public Ship Model { get; private set; }
        public string Accent { get; }                 // цвет корабля (hex-строка для привязки)
        public ShipViewModel(string accent) { Accent = accent; }

        public void Attach(Ship model)
        {
            Model = model;
            Owner = model.Owner; IsFlagship = model.IsFlagship; Label = model.Label; Length = model.Length;
            IconWidth = Geo.IconWidth(model.IsFlagship);
            IconHeight = Geo.IconHeight(model.Length);
            Sync();
        }

        /// <summary>Скопировать состояние модели в свойства для привязок.</summary>
        public void Sync()
        {
            Name = Model.Name; ClassName = Model.ClassName;
            Heading = Model.Heading; X = Model.X; Y = Model.Y;
            Hull = Model.Hull; MaxHull = Model.MaxHull; IsAlive = Model.IsAlive;
            ShieldText = $"ЩИТ {Model.Shields.Sum()}";
            Shield = Model.Shields.Sum(); MaxShield = Model.MaxShield * 4;
            foreach (var n in new[] { nameof(Shield), nameof(MaxShield), nameof(ShieldText) }) this.RaisePropertyChanged(n);
        }

        public int Shield { get; private set; }
        public int MaxShield { get; private set; }
        public double RingLeft => (IconWidth - 56) / 2;
        public double RingTop => (IconHeight - 56) / 2;
        public double HudLeft => (IconWidth - 72) / 2;
        public int Owner { get; private set; }
        public bool IsFlagship { get; private set; }
        public string Label { get; private set; }
        public int Length { get; private set; } = 1;
        public double IconWidth { get; private set; } = 30;
        public double IconHeight { get; private set; } = 30;

        string _name; public string Name { get => _name; set => this.RaiseAndSetIfChanged(ref _name, value); }
        string _className; public string ClassName { get => _className; set => this.RaiseAndSetIfChanged(ref _className, value); }
        public string ShieldText { get; private set; }
        int _x, _y, _heading;
        public int X { get => _x; set { this.RaiseAndSetIfChanged(ref _x, value); NotifyGeometry(); } }
        public int Y { get => _y; set { this.RaiseAndSetIfChanged(ref _y, value); NotifyGeometry(); } }
        public int Heading { get => _heading; set { this.RaiseAndSetIfChanged(ref _heading, value); this.RaisePropertyChanged(nameof(Angle)); NotifyGeometry(); } }
        public double Angle => Heading * 45.0;
        public double PixelX => Geo.CenterPxX(X, Heading, Length) - IconWidth / 2;
        public double PixelY => Geo.CenterPxY(Y, Heading, Length) - IconHeight / 2;
        void NotifyGeometry() { this.RaisePropertyChanged(nameof(PixelX)); this.RaisePropertyChanged(nameof(PixelY)); }

        int _hull, _maxHull;
        public int Hull { get => _hull; set => this.RaiseAndSetIfChanged(ref _hull, value); }
        public int MaxHull { get => _maxHull; set => this.RaiseAndSetIfChanged(ref _maxHull, value); }

        bool _isAlive = true;
        public bool IsAlive { get => _isAlive; set => this.RaiseAndSetIfChanged(ref _isAlive, value); }
        bool _isSelected;   // корабль, чья очередь
        public bool IsSelected { get => _isSelected; set => this.RaiseAndSetIfChanged(ref _isSelected, value); }
    }

    /// <summary>«Призрак» корабля — предпросмотр позиции и курса после манёвра.</summary>
    public sealed class GhostViewModel : ReactiveObject
    {
        bool _isVisible; public bool IsVisible { get => _isVisible; set => this.RaiseAndSetIfChanged(ref _isVisible, value); }
        string _accent = "#FFFFFF"; public string Accent { get => _accent; set => this.RaiseAndSetIfChanged(ref _accent, value); }
        public double IconWidth { get; private set; } = 30;
        public double IconHeight { get; private set; } = 30;
        public double Angle { get; private set; }
        public double PixelX { get; private set; }
        public double PixelY { get; private set; }

        public void Place(int x, int y, int heading, int length, bool flagship)
        {
            IconWidth = Geo.IconWidth(flagship);
            IconHeight = Geo.IconHeight(length);
            Angle = heading * 45.0;
            PixelX = Geo.CenterPxX(x, heading, length) - IconWidth / 2;
            PixelY = Geo.CenterPxY(y, heading, length) - IconHeight / 2;
            this.RaisePropertyChanged(nameof(IconWidth)); this.RaisePropertyChanged(nameof(IconHeight));
            this.RaisePropertyChanged(nameof(Angle));
            this.RaisePropertyChanged(nameof(PixelX)); this.RaisePropertyChanged(nameof(PixelY));
        }
    }

    /// <summary>Сектор обстрела орудия.</summary>
    public sealed class SectorViewModel
    {
        public string Points { get; set; }
        public string Fill { get; set; }
        public string Stroke { get; set; }
        public double Opacity { get; set; }
    }

    /// <summary>Линия огня с подписью шанса попадания.</summary>
    public sealed class AimViewModel
    {
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
        public double LabelX => X1 + (X2 - X1) * 0.7 - 22;
        public double LabelY => Y1 + (Y2 - Y1) * 0.7 - 12;
        public string Text { get; set; }
        public string Color { get; set; }
        public System.Windows.Media.DoubleCollection Dash { get; set; }
    }

    public sealed class BeamViewModel
    {
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
        public string Stroke { get; set; }
        public double Thickness { get; set; }
    }

    public sealed class StarViewModel
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Size { get; set; }
        public double Opacity { get; set; }
    }

    /// <summary>Значок орудия в нижней панели: горит, если орудие достаёт до врага.</summary>
    public sealed class WeaponViewModel
    {
        public string Side { get; set; }
        public string ColorHex { get; set; }
        public double Opacity { get; set; }
        public int Damage { get; set; }
        public static string ArcName(Arc a) => a switch
        {
            Arc.Prow => "НОС", Arc.Starboard => "ПРАВ", Arc.Aft => "КОРМА", _ => "ЛЕВ",
        };
    }
}
