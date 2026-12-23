// ============================================================================
//  VIEWMODEL: вся логика интерфейса и порядок хода. Использует:
//    • ReactiveObject / RaiseAndSetIfChanged — уведомления для привязок;
//    • WhenAnyValue — реактивное условие доступности команд;
//    • ToProperty (ObservableAsPropertyHelper) — вычисляемые реактивные свойства;
//    • ReactiveCommand.Create / CreateFromTask — команды, в том числе асинхронные
//      (анимация манёвра и выстрела не блокирует интерфейс).
//  Правила игры берутся из Model (Battle); здесь только связывание с UI.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading.Tasks;
using ReactiveUI;
using VoidCommand.Models;
using VoidCommand.Services;

namespace VoidCommand.ViewModels
{
    public sealed class MainViewModel : ReactiveObject
    {
        public const int CellSize = 28;
        static readonly string[] FleetNames = { "Имперский флот", "Флот Хаоса" };
        static readonly string[] Accents = { "#4C8BD9", "#8CB8EE", "#8CB8EE", "#D2473A", "#E8826F", "#E8826F" };

        readonly ISoundService _sound;
        readonly Random _rng = new Random();
        Battle _battle;
        List<MoveOption> _options = new List<MoveOption>();

        public List<CellViewModel> Cells { get; } = new List<CellViewModel>();
        public ShipViewModel[] Ships { get; }
        public IEnumerable<ShipViewModel> LeftFleet => Ships.Take(3);
        public IEnumerable<ShipViewModel> RightFleet => Ships.Skip(3);
        public GhostViewModel Ghost { get; } = new GhostViewModel();
        public ObservableCollection<SectorViewModel> Sectors { get; } = new ObservableCollection<SectorViewModel>();
        bool _moving, _firing;
        void UpdateBusy() => IsBusy = _moving || _firing;
        public ObservableCollection<AimViewModel> Aims { get; } = new ObservableCollection<AimViewModel>();
        public ObservableCollection<BeamViewModel> Beams { get; } = new ObservableCollection<BeamViewModel>();
        public ObservableCollection<WeaponViewModel> Weapons { get; } = new ObservableCollection<WeaponViewModel>();

        MoveOption _pending; public MoveOption PendingOption { get => _pending; private set => this.RaiseAndSetIfChanged(ref _pending, value); }
        bool _busy; public bool IsBusy { get => _busy; private set => this.RaiseAndSetIfChanged(ref _busy, value); }
        bool _over; public bool IsGameOver { get => _over; private set => this.RaiseAndSetIfChanged(ref _over, value); }
        bool _stuck; public bool IsStuck { get => _stuck; private set => this.RaiseAndSetIfChanged(ref _stuck, value); }
        bool _moved; public bool HasMoved { get => _moved; private set => this.RaiseAndSetIfChanged(ref _moved, value); }
        string _status = ""; public string Status { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }
        string _turnText = ""; public string TurnText { get => _turnText; private set => this.RaiseAndSetIfChanged(ref _turnText, value); }
        string _resultText = ""; public string ResultText { get => _resultText; private set => this.RaiseAndSetIfChanged(ref _resultText, value); }
        ShipViewModel _selected; public ShipViewModel SelectedShip { get => _selected; private set => this.RaiseAndSetIfChanged(ref _selected, value); }

        readonly ObservableAsPropertyHelper<string> _phaseText;
        public string PhaseText => _phaseText.Value;

        public ReactiveCommand<CellViewModel, Unit> SelectCellCommand { get; }
        public ReactiveCommand<ShipViewModel, Unit> SelectShipCommand { get; }
        public ReactiveCommand<Unit, Unit> ConfirmMoveCommand { get; }
        public ReactiveCommand<Unit, Unit> CancelPlanCommand { get; }
        public ReactiveCommand<Unit, Unit> EmergencyCommand { get; }
        public ReactiveCommand<Unit, Unit> EndTurnCommand { get; }
        public ReactiveCommand<Unit, Unit> NewGameCommand { get; }

        public MainViewModel(ISoundService sound)
        {
            _sound = sound;
            Ships = Accents.Select(a => new ShipViewModel(a)).ToArray();
            for (int y = 0; y < Battle.Height; y++)
                for (int x = 0; x < Battle.Width; x++)
                    Cells.Add(new CellViewModel(x, y));

            _phaseText = this.WhenAnyValue(x => x.HasMoved, x => x.IsGameOver, x => x.IsBusy,
                    (moved, over, busy) => over ? "КОНЕЦ БОЯ" : busy && _moving ? "МАНЁВР" : (moved ? "ОГОНЬ" : "МАНЁВР И ОГОНЬ"))
                .ToProperty(this, x => x.PhaseText);
            var free = this.WhenAnyValue(x => x.IsBusy, x => x.IsGameOver, (b, g) => !b && !g);
            var canMove = this.WhenAnyValue(x => x.PendingOption, x => x.IsBusy, (o, b) => o != null && !b);
            SelectCellCommand = ReactiveCommand.Create<CellViewModel>(OnCellClicked);
            SelectShipCommand = ReactiveCommand.CreateFromTask<ShipViewModel>(AttackAsync, free);
            ConfirmMoveCommand = ReactiveCommand.CreateFromTask(ConfirmMoveAsync, canMove);
            CancelPlanCommand = ReactiveCommand.Create(() => { PendingOption = null; RefreshPlan(); }, canMove);
            EmergencyCommand = ReactiveCommand.Create(Emergency, this.WhenAnyValue(x => x.IsStuck));
            EndTurnCommand = ReactiveCommand.Create(EndTurn, free);
            NewGameCommand = ReactiveCommand.Create(NewGame, this.WhenAnyValue(x => x.IsBusy, b => !b));
            new[] { SelectCellCommand.ThrownExceptions, SelectShipCommand.ThrownExceptions, ConfirmMoveCommand.ThrownExceptions, EndTurnCommand.ThrownExceptions }
                .Merge().Subscribe(ex => { _moving = _firing = false; UpdateBusy(); Reject("Ошибка: " + ex.Message); });
            NewGame();
        }

        void NewGame()
        {
            _battle = new Battle();
            for (int i = 0; i < Ships.Length; i++) Ships[i].Attach(_battle.Ships[i]);
            Beams.Clear();
            IsGameOver = false;
            StartTurn();
        }

        ShipViewModel Vm(Ship s) => Ships[Array.IndexOf(_battle.Ships, s)];
        static double Px(double cell) => (cell + 0.5) * CellSize;

        void StartTurn()
        {
            PendingOption = null;
            RefreshAll();
            Status = IsStuck ? "Путь закрыт — нажмите РАЗВОРОТ" : "Выберите зелёную клетку";
        }

        void RefreshAll()
        {
            var s = _battle.ActiveShip;
            SelectedShip = Vm(s);
            foreach (var v in Ships) { v.Sync(); v.IsSelected = !IsGameOver && v == SelectedShip; }
            HasMoved = s.HasMoved;
            _options = (!IsGameOver && !s.HasMoved) ? _battle.GetMoveOptions(s) : new List<MoveOption>();
            IsStuck = !IsGameOver && !s.HasMoved && _options.Count == 0;
            TurnText = $"РАУНД {_battle.Round}  ·  {FleetNames[s.Owner]}  ·  {s.Name}";
            RefreshPlan();
        }

        /// <summary>Подсветка клеток, «призрак», линии огня и значки орудий.</summary>
        void RefreshPlan()
        {
            var s = _battle.ActiveShip;
            foreach (var c in Cells) c.Kind = CellKind.Empty;
            foreach (var o in _options) Cells[o.End.Y * Battle.Width + o.End.X].Kind = CellKind.Option;

            var p = PendingOption;
            var pos = p == null ? (X: s.X, Y: s.Y, H: s.Heading) : p.End;
            Ghost.IsVisible = p != null;
            if (p != null)
            {
                Cells[pos.Y * Battle.Width + pos.X].Kind = CellKind.Selected;
                Ghost.Accent = SelectedShip.Accent;
                Ghost.Place(pos.X, pos.Y, pos.H, s.Length, s.IsFlagship);
            }

            Aims.Clear();
            Sectors.Clear();
            var none = new List<(Ship Target, List<Weapon> Weapons, int Chance)>();
            var now = IsGameOver || _moving ? none : _battle.TargetsFrom(s, s.X, s.Y, s.Heading);
            var later = IsGameOver || p == null ? none : _battle.TargetsFrom(s, pos.X, pos.Y, pos.H);
            if (!IsGameOver && !_moving)
            {
                AddSectors(s, s.X, s.Y, s.Heading, p == null ? 1.0 : 0.3);
                if (p != null) AddSectors(s, pos.X, pos.Y, pos.H, 1.0);
            }
            AddAims(s, s.X, s.Y, s.Heading, now, "#FF5A4A", false);
            if (p != null) AddAims(s, pos.X, pos.Y, pos.H, later, "#FFE45C", true);
            var targets = p == null ? now : later;

            Weapons.Clear();
            foreach (var w in s.Weapons)
                Weapons.Add(new WeaponViewModel
                {
                    Side = WeaponViewModel.ArcName(w.Arc), Damage = w.Damage, ColorHex = ArcColors.Stroke(w.Arc),
                    Opacity = targets.Any(t => t.Weapons.Contains(w)) ? 1.0 : 0.25,
                });
        }

        void AddSectors(Ship s, int x, int y, int h, double opacity)
        {
            double back = (s.Length - 1) / 2.0;
            double cx = Px(x - Dir.VX(h) * back), cy = Px(y - Dir.VY(h) * back);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var w in s.Weapons)
            {
                var pts = new List<string> { FormattableString.Invariant($"{cx},{cy}") };
                for (int i = 0; i <= 16; i++)
                {
                    double a = Dir.AngleRad(h) + (w.CenterDeg - w.HalfDeg + w.HalfDeg * i / 8.0) * Math.PI / 180.0;
                    double r = w.Range * CellSize;
                    pts.Add((cx + Math.Cos(a) * r).ToString(inv) + "," + (cy + Math.Sin(a) * r).ToString(inv));
                }
                Sectors.Add(new SectorViewModel
                {
                    Points = string.Join(" ", pts), Fill = ArcColors.Fill(w.Arc), Stroke = ArcColors.Stroke(w.Arc),
                    Opacity = w.Used ? opacity * 0.25 : opacity,
                });
            }
        }

        void AddAims(Ship s, int x, int y, int h, List<(Ship Target, List<Weapon> Weapons, int Chance)> targets, string color, bool dashed)
        {
            double back = (s.Length - 1) / 2.0;
            foreach (var t in targets)
                Aims.Add(new AimViewModel
                {
                    X1 = Px(x - Dir.VX(h) * back), Y1 = Px(y - Dir.VY(h) * back),
                    X2 = Px(t.Target.CenterX), Y2 = Px(t.Target.CenterY),
                    Text = t.Chance + "%", Color = color,
                    Dash = dashed ? new System.Windows.Media.DoubleCollection { 3, 2 } : null,
                });
        }

        void Reject(string message) { Status = message; _sound.Invalid(); }

        void OnCellClicked(CellViewModel c)
        {
            if (IsGameOver) { Reject("Бой окончен"); return; }
            if (_moving) { Reject("Дождитесь конца манёвра"); return; }
            var at = _battle.AtCell(c.X, c.Y);
            if (at != null) { SelectShipCommand.Execute(Vm(at)).Subscribe(); return; }
            if (IsBusy) { Reject("Дождитесь конца действия"); return; }
            var opt = _options.FirstOrDefault(o => o.End.X == c.X && o.End.Y == c.Y);
            if (opt == null) { Reject(HasMoved ? "Корабль уже переместился" : "Сюда лететь нельзя"); return; }
            if (PendingOption == opt) { ConfirmMoveCommand.Execute().Subscribe(); return; }   // второй клик = лететь
            PendingOption = opt;
            RefreshPlan();
            Status = Aims.Count > 0 ? $"Отсюда достанете целей: {Aims.Count}. Щёлкните ещё раз" : "Отсюда стрелять не по кому";
        }

        async Task ConfirmMoveAsync()
        {
            var ship = _battle.ActiveShip;
            var vm = Vm(ship);
            if (IsBusy) return;
            string error = _battle.BeginMove(ship, PendingOption);
            if (error != null) { Reject(error); return; }

            _moving = true; UpdateBusy();
            Status = "Корабль выполняет манёвр";
            PendingOption = null; _options = new List<MoveOption>(); HasMoved = true;
            RefreshPlan();
            _sound.Move();
            while (!IsGameOver && _battle.StepMove(ship))
            {
                vm.Heading = ship.Heading; vm.X = ship.X; vm.Y = ship.Y;
                RefreshPlan();
                await Task.Delay(90);
            }
            _moving = false; UpdateBusy();
            if (IsGameOver) return;
            RefreshAll();
            Status = Aims.Count > 0 ? "Щёлкните по врагу на линии — залп!" : "Нажмите ДАЛЬШЕ";
        }

        /// <summary>Клик по врагу — залп всеми орудиями, которые до него достают.</summary>
        async Task AttackAsync(ShipViewModel v)
        {
            var s = _battle.ActiveShip;
            var t = v.Model;
            if (_moving) { Reject("Дождитесь конца манёвра"); return; }
            if (IsGameOver || _firing) { Reject(IsGameOver ? "Бой окончен" : "Орудия ещё стреляют"); return; }
            if (t.Owner == s.Owner || !t.IsAlive) { Reject($"Сейчас очередь корабля {s.Name}"); return; }
            var ready = s.Weapons.Where(w => _battle.GetWeaponStatus(s, w, t) == WeaponStatus.Ready).ToList();
            if (ready.Count == 0) { Reject("Орудия не достают до этой цели"); return; }

            _firing = true; UpdateBusy();
            int hits = 0, damage = 0, shield = 0;
            foreach (var w in ready)
            {
                if (!t.IsAlive) break;
                if (_battle.GetWeaponStatus(s, w, t) != WeaponStatus.Ready) continue;
                var r = _battle.Fire(s, w, t, _rng);
                var beam = new BeamViewModel
                {
                    X1 = Px(s.CenterX), Y1 = Px(s.CenterY), X2 = Px(t.CenterX), Y2 = Px(t.CenterY),
                    Stroke = r.Hit ? ArcColors.Stroke(w.Arc) : "#8A8574", Thickness = r.Hit ? 5 : 2,
                };
                Beams.Add(beam);
                _sound.Fire();
                await Task.Delay(300);
                if (r.Hit) { hits++; damage += r.HullDamage; shield += r.ShieldDamage; _sound.Hit(); } else _sound.Miss();
                v.Sync();
                Beams.Remove(beam);
            }
            _firing = false; UpdateBusy();
            if (_battle.IsFinished) { ShowResult(); return; }
            RefreshAll();
            Status = hits == 0 ? "Промах!" : $"Попаданий: {hits}. Корпус −{damage}, щит −{shield}" + (t.IsAlive ? "" : ". Уничтожен!");
        }

        void Emergency()
        {
            string error = _battle.TryEmergencyTurn(_battle.ActiveShip, 1);
            if (error != null) { Reject(error); return; }
            RefreshAll();
            Status = "Разворот выполнен";
        }

        void EndTurn()
        {
            string error = _battle.TryEndTurn();
            if (error != null) { Reject(error); return; }
            if (_battle.IsFinished) ShowResult(); else StartTurn();
        }

        void ShowResult()
        {
            IsGameOver = true;
            PendingOption = null;
            RefreshAll();
            ResultText = _battle.Winner >= 0 ? "ПОБЕДА\n" + FleetNames[_battle.Winner] : "НИЧЬЯ";
            Status = "Бой окончен";
            _sound.Victory();
        }
    }
}
