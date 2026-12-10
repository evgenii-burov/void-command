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
        Dictionary<Ship, List<WeaponViewModel>> _weapons = new Dictionary<Ship, List<WeaponViewModel>>();

        // ------------------------------------------------------------------
        //  Данные для привязок
        // ------------------------------------------------------------------
        public List<CellViewModel> Cells { get; } = new List<CellViewModel>();
        public ShipViewModel[] Ships { get; }
        public GhostViewModel Ghost { get; } = new GhostViewModel();
        public MarkViewModel SelectMark { get; } = new MarkViewModel();
        public MarkViewModel TargetMark { get; } = new MarkViewModel();
        public List<StarViewModel> Stars { get; } = new List<StarViewModel>();
        public ObservableCollection<BeamViewModel> Beams { get; } = new ObservableCollection<BeamViewModel>();
        public ObservableCollection<SectorViewModel> Sectors { get; } = new ObservableCollection<SectorViewModel>();
        public ObservableCollection<string> Log { get; } = new ObservableCollection<string>();

        int _activePlayer; public int ActivePlayer { get => _activePlayer; private set => this.RaiseAndSetIfChanged(ref _activePlayer, value); }
        int _round = 1; public int Round { get => _round; private set => this.RaiseAndSetIfChanged(ref _round, value); }
        MoveOption _pendingOption; public MoveOption PendingOption { get => _pendingOption; private set => this.RaiseAndSetIfChanged(ref _pendingOption, value); }
        string _pendingPath = ""; public string PendingPath { get => _pendingPath; private set => this.RaiseAndSetIfChanged(ref _pendingPath, value); }
        bool _isMoving; public bool IsMoving { get => _isMoving; private set => this.RaiseAndSetIfChanged(ref _isMoving, value); }
        bool _isFiring; public bool IsFiring { get => _isFiring; private set => this.RaiseAndSetIfChanged(ref _isFiring, value); }
        bool _isStuck; public bool IsStuck { get => _isStuck; private set => this.RaiseAndSetIfChanged(ref _isStuck, value); }
        bool _isGameOver; public bool IsGameOver { get => _isGameOver; private set => this.RaiseAndSetIfChanged(ref _isGameOver, value); }
        bool _selectedMoved; public bool SelectedMoved { get => _selectedMoved; private set => this.RaiseAndSetIfChanged(ref _selectedMoved, value); }
        bool _showSectors = true; public bool ShowSectors { get => _showSectors; set => this.RaiseAndSetIfChanged(ref _showSectors, value); }
        string _status = ""; public string Status { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }
        string _turnText = ""; public string TurnText { get => _turnText; private set => this.RaiseAndSetIfChanged(ref _turnText, value); }
        string _resultText = ""; public string ResultText { get => _resultText; private set => this.RaiseAndSetIfChanged(ref _resultText, value); }
        string _moveHint = ""; public string MoveHint { get => _moveHint; private set => this.RaiseAndSetIfChanged(ref _moveHint, value); }
        string _targetText = ""; public string TargetText { get => _targetText; private set => this.RaiseAndSetIfChanged(ref _targetText, value); }
        string _selectedText = ""; public string SelectedText { get => _selectedText; private set => this.RaiseAndSetIfChanged(ref _selectedText, value); }
        ShipViewModel _selectedShip; public ShipViewModel SelectedShip { get => _selectedShip; private set => this.RaiseAndSetIfChanged(ref _selectedShip, value); }
        ShipViewModel _target; public ShipViewModel Target { get => _target; private set => this.RaiseAndSetIfChanged(ref _target, value); }
        CellViewModel _targetCell; public CellViewModel TargetCell { get => _targetCell; private set => this.RaiseAndSetIfChanged(ref _targetCell, value); }
        IReadOnlyList<WeaponViewModel> _activeWeapons = new List<WeaponViewModel>();
        public IReadOnlyList<WeaponViewModel> ActiveWeapons { get => _activeWeapons; private set => this.RaiseAndSetIfChanged(ref _activeWeapons, value); }

        // Вычисляемые реактивные свойства (ToProperty)
        readonly ObservableAsPropertyHelper<string> _phaseText;
        readonly ObservableAsPropertyHelper<bool> _hasPath;
        public string PhaseText => _phaseText.Value;
        public bool HasPath => _hasPath.Value;

        // Команды
        public ReactiveCommand<CellViewModel, Unit> SelectCellCommand { get; }
        public ReactiveCommand<ShipViewModel, Unit> SelectShipCommand { get; }
        public ReactiveCommand<Unit, Unit> NextShipCommand { get; }
        public ReactiveCommand<Unit, Unit> ConfirmMoveCommand { get; }
        public ReactiveCommand<Unit, Unit> CancelPlanCommand { get; }
        public ReactiveCommand<Unit, Unit> EmergencyLeftCommand { get; }
        public ReactiveCommand<Unit, Unit> EmergencyRightCommand { get; }
        public ReactiveCommand<Unit, Unit> EndTurnCommand { get; }
        public ReactiveCommand<Unit, Unit> NewGameCommand { get; }

        // ------------------------------------------------------------------
        //  Конструктор
        // ------------------------------------------------------------------
        public MainViewModel(ISoundService sound)
        {
            _sound = sound;
            Ships = Accents.Select(a => new ShipViewModel(a)).ToArray();

            for (int y = 0; y < Battle.Height; y++)
                for (int x = 0; x < Battle.Width; x++)
                    Cells.Add(new CellViewModel(x, y));

            var r = new Random(42);
            for (int i = 0; i < 260; i++)
                Stars.Add(new StarViewModel
                {
                    X = r.NextDouble() * Battle.Width * CellSize,
                    Y = r.NextDouble() * Battle.Height * CellSize,
                    Size = 1 + r.NextDouble() * 1.6,
                    Opacity = 0.25 + r.NextDouble() * 0.7,
                });

            // --- реактивные вычисляемые свойства ---
            _phaseText = this.WhenAnyValue(x => x.IsGameOver, x => x.IsMoving, x => x.SelectedMoved,
                    (over, moving, moved) => over ? "БОЙ ОКОНЧЕН" : (moving ? "ИДЁТ МАНЁВР" : (moved ? "МАНЁВР ВЫПОЛНЕН" : "ПЛАНИРОВАНИЕ МАНЁВРА")))
                .ToProperty(this, x => x.PhaseText);
            _hasPath = this.WhenAnyValue(x => x.PendingPath).Select(p => !string.IsNullOrEmpty(p))
                .ToProperty(this, x => x.HasPath);

            // Показ секторов обстрела включается и выключается реактивно
            this.WhenAnyValue(x => x.ShowSectors).Subscribe(_ => { if (_battle != null) RefreshSectors(); });

            // --- условия доступности команд (правила игры на уровне UI) ---
            var canConfirm = this.WhenAnyValue(x => x.PendingOption, x => x.IsMoving, x => x.IsGameOver,
                (o, m, g) => o != null && !m && !g);
            var canEmergency = this.WhenAnyValue(x => x.IsStuck, x => x.IsMoving, x => x.IsGameOver,
                (s, m, g) => s && !m && !g);
            var canSwitch = this.WhenAnyValue(x => x.IsMoving, x => x.IsGameOver, (m, g) => !m && !g);
            var canEnd = this.WhenAnyValue(x => x.IsMoving, x => x.IsFiring, x => x.IsGameOver, (m, f, g) => !m && !f && !g);
            var canNew = this.WhenAnyValue(x => x.IsMoving, x => x.IsFiring, (m, f) => !m && !f);

            SelectCellCommand = ReactiveCommand.Create<CellViewModel>(OnCellClicked);
            SelectShipCommand = ReactiveCommand.Create<ShipViewModel>(SelectShip);
            NextShipCommand = ReactiveCommand.Create(NextShip, canSwitch);
            ConfirmMoveCommand = ReactiveCommand.CreateFromTask(ConfirmMoveAsync, canConfirm);   // асинхронная анимация манёвра
            CancelPlanCommand = ReactiveCommand.Create(CancelPlan, canConfirm);
            EmergencyLeftCommand = ReactiveCommand.Create(() => Emergency(-1), canEmergency);
            EmergencyRightCommand = ReactiveCommand.Create(() => Emergency(1), canEmergency);
            EndTurnCommand = ReactiveCommand.Create(EndTurn, canEnd);     // причину отказа показываем сообщением и звуком
            NewGameCommand = ReactiveCommand.Create(NewGame, canNew);

            // Любое исключение команды превращаем в сообщение, а не в падение программы.
            new[]
            {
                SelectCellCommand.ThrownExceptions, SelectShipCommand.ThrownExceptions, NextShipCommand.ThrownExceptions,
                ConfirmMoveCommand.ThrownExceptions, CancelPlanCommand.ThrownExceptions, EmergencyLeftCommand.ThrownExceptions,
                EmergencyRightCommand.ThrownExceptions, EndTurnCommand.ThrownExceptions, NewGameCommand.ThrownExceptions,
            }.Merge().Subscribe(ex => { IsMoving = false; IsFiring = false; Reject("Ошибка: " + ex.Message); });

            NewGame();
        }

        // ------------------------------------------------------------------
        //  Новая игра
        // ------------------------------------------------------------------
        void NewGame()
        {
            _battle = new Battle();
            for (int i = 0; i < Ships.Length; i++) Ships[i].Attach(_battle.Ships[i]);

            _weapons = new Dictionary<Ship, List<WeaponViewModel>>();
            foreach (var s in _battle.Ships)
                _weapons[s] = s.Weapons.Select(w => new WeaponViewModel(s, w, FireAsync)).ToList();

            // Ошибки команд стрельбы не должны ронять программу: показываем сообщение и возвращаем интерфейс в рабочее состояние.
            foreach (var list in _weapons.Values)
                foreach (var wv in list)
                    wv.FireCommand.ThrownExceptions.Subscribe(OnFireFailed);

            Beams.Clear();
            Log.Clear();
            Ghost.IsVisible = false;
            SelectedShip = null; Target = null; TargetCell = null; PendingOption = null; PendingPath = "";
            IsMoving = false; IsFiring = false; IsGameOver = false; ResultText = "";
            AddLog("Бой начался! Каждый корабль обязан сделать манёвр, а стрелять можно в любой момент своего хода.");
            RefreshAll();
            Status = TurnIntro();
        }

        string TurnIntro()
            => $"Игрок {ActivePlayer + 1} ({FleetNames[ActivePlayer]}): выберите корабль и конечную клетку манёвра. Стрелять можно в любой момент — сектора орудий подсвечены на поле.";

        // ------------------------------------------------------------------
        //  Единая точка обновления всего состояния интерфейса
        // ------------------------------------------------------------------
        ShipViewModel Vm(Ship s) => s == null ? null : Ships[Array.IndexOf(_battle.Ships, s)];

        void RefreshAll()
        {
            bool over = _battle.IsFinished;
            Round = _battle.Round; ActivePlayer = _battle.ActivePlayer;

            // корректный выбор корабля и цели
            if (!over)
            {
                var own = _battle.Fleet(ActivePlayer).Where(s => s.IsAlive).ToList();
                if (SelectedShip == null || !SelectedShip.Model.IsAlive || SelectedShip.Model.Owner != ActivePlayer)
                {
                    SelectedShip = Vm(own.FirstOrDefault(s => !s.HasMoved) ?? own.First());
                    PendingOption = null;
                }
                if (TargetCell != null && !_battle.HasAsteroid(TargetCell.X, TargetCell.Y)) TargetCell = null;
                if (TargetCell == null && (Target == null || !Target.Model.IsAlive || Target.Model.Owner == ActivePlayer)) AutoTarget();
            }
            var sel = over ? null : SelectedShip?.Model;

            foreach (var c in Cells)
            {
                bool rock = _battle.HasAsteroid(c.X, c.Y);
                c.IsAsteroid = rock;
                c.AsteroidOpacity = rock ? 0.45 + 0.55 * _battle.Asteroids[(c.X, c.Y)] / Battle.AsteroidMaxHp : 1.0;
            }

            for (int i = 0; i < Ships.Length; i++)
            {
                var m = _battle.Ships[i]; var v = Ships[i];
                v.Sync();
                v.IsActive = !over && m.IsAlive && m.Owner == ActivePlayer;
                v.IsSelected = !over && m.IsAlive && v == SelectedShip;
                v.IsTarget = !over && m.IsAlive && v == Target && TargetCell == null;
                v.StateText = !m.IsAlive ? "УНИЧТОЖЕН" : (v.IsActive ? (m.IsMoving ? "в манёвре" : (m.HasMoved ? "манёвр выполнен" : "ждёт манёвра")) : "");
            }

            SelectedMoved = sel != null && sel.HasMoved;
            _options = (sel != null && !sel.HasMoved) ? _battle.GetMoveOptions(sel) : new List<MoveOption>();
            if (PendingOption != null && !_options.Any(o => o.End.X == PendingOption.End.X && o.End.Y == PendingOption.End.Y)) PendingOption = null;
            IsStuck = sel != null && !sel.HasMoved && _options.Count == 0;

            SelectedText = sel == null ? "" : $"{sel.Name}  ({sel.ClassName}, {sel.Length} кл.)";
            MoveHint = sel == null ? "" : (sel.HasMoved
                ? "Манёвр выбран. Стрелять можно в любой момент; затем выберите другой корабль."
                : $"Первые {sel.MinStraight} кл. перед носом — только прямо (красные). Дальше можно ещё прямо (золотые) или плавно повернуть (голубые).");

            TurnText = over ? "БОЙ ОКОНЧЕН"
                : $"РАУНД {Round}/{Battle.MaxRounds}  ·  ХОД ИГРОКА {ActivePlayer + 1}: {FleetNames[ActivePlayer]}  ·  ждут манёвра: {_battle.UnmovedCount(ActivePlayer)}";

            RefreshHighlights();
            UpdatePlan();
            UpdateMarks();
            RefreshSectors();
            RefreshWeapons();
        }

        void AutoTarget()
        {
            var from = SelectedShip?.Model ?? _battle.Fleet(ActivePlayer).FirstOrDefault(s => s.IsAlive);
            Target = from == null ? null : Vm(_battle.NearestEnemy(from));
            TargetCell = null;
        }

        // ------------------------------------------------------------------
        //  Подсветка клеток, предпросмотр манёвра, метки, сектора
        // ------------------------------------------------------------------
        CellViewModel CellAt(int x, int y) => Battle.Inside(x, y) ? Cells[y * Battle.Width + x] : null;

        void ClearHighlights()
        {
            foreach (var c in Cells) c.Kind = c.IsAsteroid ? CellKind.Asteroid : CellKind.Empty;
        }

        void RefreshHighlights()
        {
            ClearHighlights();
            var sel = SelectedShip?.Model;
            if (sel == null || _battle.IsFinished || sel.HasMoved) return;

            // обязательный прямой участок
            int vx = Dir.VX(sel.Heading), vy = Dir.VY(sel.Heading);
            for (int i = 1; i <= sel.MinStraight; i++)
            {
                var c = CellAt(sel.X + vx * i, sel.Y + vy * i);
                if (c != null && !c.IsAsteroid) c.Kind = CellKind.Forced;
            }
            // конечные клетки допустимых манёвров
            foreach (var o in _options)
            {
                var c = CellAt(o.End.X, o.End.Y);
                if (c == null) continue;
                c.Kind = (PendingOption != null && o.End.X == PendingOption.End.X && o.End.Y == PendingOption.End.Y)
                    ? CellKind.Selected
                    : (o.Turn == 0 ? CellKind.Option : CellKind.Curve);
            }
        }

        static string Pt(double x, double y)
            => string.Format(CultureInfo.InvariantCulture, "{0:0.#},{1:0.#}", x, y);

        /// <summary>Линия выбранного манёвра и «призрак» корабля в конечной точке.</summary>
        void UpdatePlan()
        {
            var sel = SelectedShip?.Model;
            if (PendingOption == null || sel == null || sel.HasMoved || _battle.IsFinished)
            {
                PendingPath = "";
                Ghost.IsVisible = false;
                return;
            }
            var pts = new List<string> { Pt((sel.X + 0.5) * CellSize, (sel.Y + 0.5) * CellSize) };
            foreach (var st in PendingOption.Steps) pts.Add(Pt((st.X + 0.5) * CellSize, (st.Y + 0.5) * CellSize));
            PendingPath = string.Join(" ", pts);

            var end = PendingOption.End;
            Ghost.Accent = SelectedShip.Accent;
            Ghost.Place(end.X, end.Y, end.H, sel.Length, sel.IsFlagship);
            Ghost.IsVisible = true;
        }

        void UpdateMarks()
        {
            bool over = _battle.IsFinished;
            var sel = SelectedShip?.Model;
            SelectMark.IsVisible = !over && sel != null;
            if (SelectMark.IsVisible)
            {
                SelectMark.Size = CellSize * (sel.Length + 0.6);
                SelectMark.CenterX = (sel.CenterX + 0.5) * CellSize;
                SelectMark.CenterY = (sel.CenterY + 0.5) * CellSize;
            }

            TargetMark.IsVisible = false;
            if (over) return;
            if (TargetCell != null)
            {
                TargetMark.Size = CellSize * 1.15;
                TargetMark.CenterX = (TargetCell.X + 0.5) * CellSize;
                TargetMark.CenterY = (TargetCell.Y + 0.5) * CellSize;
                TargetMark.IsVisible = true;
            }
            else if (Target != null && Target.Model.IsAlive)
            {
                var t = Target.Model;
                TargetMark.Size = CellSize * (t.Length + 0.6);
                TargetMark.CenterX = (t.CenterX + 0.5) * CellSize;
                TargetMark.CenterY = (t.CenterY + 0.5) * CellSize;
                TargetMark.IsVisible = true;
            }
        }

        /// <summary>Треугольные сектора обстрела всех орудий выбранного корабля.</summary>
        void RefreshSectors()
        {
            Sectors.Clear();
            var sel = SelectedShip?.Model;
            if (sel == null || _battle.IsFinished || !ShowSectors) return;

            double cx = (sel.CenterX + 0.5) * CellSize, cy = (sel.CenterY + 0.5) * CellSize;
            double heading = Dir.AngleRad(sel.Heading);
            foreach (var w in sel.Weapons)
            {
                double r = w.Range * CellSize;
                double a0 = heading + (w.CenterDeg - w.HalfDeg) * Math.PI / 180.0;
                double a1 = heading + (w.CenterDeg + w.HalfDeg) * Math.PI / 180.0;
                int n = Math.Max(2, (int)(w.HalfDeg * 2 / 8));
                var pts = new List<string> { Pt(cx, cy) };
                for (int i = 0; i <= n; i++)
                {
                    double a = a0 + (a1 - a0) * i / n;
                    pts.Add(Pt(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r));
                }
                Sectors.Add(new SectorViewModel
                {
                    Points = string.Join(" ", pts),
                    Fill = ArcColors.Fill(w.Arc),
                    Stroke = ArcColors.Stroke(w.Arc),
                    Opacity = w.Used ? 0.25 : 1.0,        // уже стрелявшие орудия бледнеют
                    Name = w.Name,
                });
            }
        }

        void RefreshWeapons()
        {
            var sel = SelectedShip?.Model;
            if (sel == null || _battle.IsFinished)
            {
                ActiveWeapons = new List<WeaponViewModel>();
                TargetText = "";
                return;
            }

            // Цель-астероид могла быть уже разрушена выстрелом — тогда сбрасываем её и берём ближайшего врага.
            if (TargetCell != null && !_battle.HasAsteroid(TargetCell.X, TargetCell.Y))
            {
                TargetCell = null;
                if (Target == null || !Target.Model.IsAlive) AutoTarget();
            }

            Ship tgt = TargetCell == null ? Target?.Model : null;
            if (TargetCell != null)
                TargetText = $"Цель: астероид ({TargetCell.X},{TargetCell.Y}), прочность {_battle.Asteroids[(TargetCell.X, TargetCell.Y)]}/{Battle.AsteroidMaxHp}";
            else if (tgt != null)
                TargetText = $"Цель: {tgt.Name} · дистанция {Battle.Distance(sel, tgt):0.0} кл.";
            else
                TargetText = "Цель не выбрана";

            ActiveWeapons = _weapons[sel];
            foreach (var wv in _weapons[sel])
            {
                var st = TargetCell != null
                    ? _battle.GetWeaponStatusAtAsteroid(sel, wv.Model, TargetCell.X, TargetCell.Y)
                    : _battle.GetWeaponStatus(sel, wv.Model, tgt);
                wv.Update(st, IsFiring);
            }
        }

        // ------------------------------------------------------------------
        //  Выбор кораблей, целей и клеток
        // ------------------------------------------------------------------
        void Reject(string message)
        {
            Status = message;
            _sound.Invalid();          // отклик на любое недопустимое действие
        }

        void SelectShip(ShipViewModel v)
        {
            if (v == null) return;
            if (IsGameOver) { Reject("Бой окончен. Начните новую игру."); return; }
            var m = v.Model;
            if (!m.IsAlive) { Reject($"{m.Name} уничтожен."); return; }

            if (m.Owner != _battle.ActivePlayer)           // клик по вражескому кораблю = выбор цели
            {
                Target = v; TargetCell = null;
                UpdateMarks(); RefreshWeapons();
                Status = $"Цель выбрана: {m.Name}.";
                return;
            }

            if (IsMoving) { Reject("Идёт манёвр: пока он не закончится, сменить корабль нельзя (стрелять можно)."); return; }
            if (SelectedShip == v && !m.HasMoved)
            {
                Reject($"Корабль обязан двигаться! Кликните подсвеченную конечную клетку: первые {m.MinStraight} кл. — только прямо.");
                return;
            }

            SelectedShip = v;
            PendingOption = null;
            AutoTarget();
            RefreshAll();
            Status = m.HasMoved
                ? $"{m.Name}: манёвр уже выбран. Можно стрелять или выбрать другой корабль."
                : $"{m.Name}: выберите конечную клетку манёвра (красные — обязательный прямой участок).";
        }

        void NextShip()
        {
            var own = _battle.Fleet(_battle.ActivePlayer).Where(s => s.IsAlive).ToList();
            var pending = own.Where(s => !s.HasMoved).ToList();
            if (pending.Count == 0) { Reject("Все корабли уже сделали манёвр. Можно стрелять или завершить ход (Space)."); return; }

            int cur = SelectedShip == null ? -1 : own.IndexOf(SelectedShip.Model);
            var next = pending.FirstOrDefault(s => own.IndexOf(s) > cur) ?? pending.First();
            SelectedShip = Vm(next);
            PendingOption = null;
            AutoTarget();
            RefreshAll();
            Status = $"{next.Name}: выберите конечную клетку манёвра.";
        }

        void OnCellClicked(CellViewModel c)
        {
            if (IsGameOver) { Reject("Бой окончен. Начните новую игру."); return; }

            var at = _battle.AtCell(c.X, c.Y);
            if (at != null) { SelectShip(Vm(at)); return; }             // клик по кораблю — выбор корабля/цели

            if (_battle.HasAsteroid(c.X, c.Y))                          // клик по астероиду — выбор цели для разрушения
            {
                TargetCell = c; Target = null;
                UpdateMarks(); RefreshWeapons();
                Status = $"Цель: астероид, прочность {_battle.Asteroids[(c.X, c.Y)]}/{Battle.AsteroidMaxHp}. Стреляйте орудием, у которого астероид в секторе.";
                return;
            }

            var s = SelectedShip?.Model;
            if (s == null) { Reject("Сначала выберите свой корабль."); return; }
            if (IsMoving) { Reject("Идёт манёвр: менять курс нельзя, но стрелять можно."); return; }
            if (s.HasMoved) { Reject($"{s.Name} уже выбрал манёвр: стреляйте или выберите другой корабль."); return; }

            var opt = _options.FirstOrDefault(o => o.End.X == c.X && o.End.Y == c.Y);
            if (opt != null)
            {
                bool same = PendingOption != null && PendingOption.End.X == opt.End.X && PendingOption.End.Y == opt.End.Y;
                PendingOption = same ? null : opt;                      // повторный клик снимает выбор
                RefreshHighlights();
                UpdatePlan();
                Status = same ? "Выбор снят." : $"Манёвр: {opt.Describe()}. Подтвердите (Enter).";
                return;
            }

            int vx = Dir.VX(s.Heading), vy = Dir.VY(s.Heading);
            for (int i = 1; i <= s.MinStraight; i++)
                if (s.X + vx * i == c.X && s.Y + vy * i == c.Y)
                {
                    Reject($"Это обязательный прямой участок: первые {s.MinStraight} кл. перед носом корабль идёт только прямо. Выберите клетку дальше.");
                    return;
                }
            Reject("Туда лететь нельзя. Выберите подсвеченную клетку: золотая — прямо, голубая — с плавным поворотом.");
        }

        void CancelPlan()
        {
            PendingOption = null;
            RefreshHighlights();
            UpdatePlan();
            Status = "Выбор манёвра сброшен.";
        }

        // ------------------------------------------------------------------
        //  Манёвр (асинхронная пошаговая анимация; стрелять можно во время неё)
        // ------------------------------------------------------------------
        async Task ConfirmMoveAsync()
        {
            var vm = SelectedShip;
            var ship = vm.Model;
            var opt = PendingOption;

            string error = _battle.BeginMove(ship, opt);
            if (error != null) { Reject(error); return; }

            string desc = opt.Describe();
            PendingOption = null;
            IsMoving = true;
            try
            {
                Ghost.IsVisible = false; PendingPath = "";
                ClearHighlights();
                SelectedMoved = true;
                AddLog($"{ship.Name}: манёвр — {desc}.");
                _sound.Move();
                Status = $"{ship.Name} идёт по курсу. Пока корабль в движении, его орудия можно использовать — сектора меняются на ходу.";
                RefreshWeapons();

                while (_battle.StepMove(ship))                  // по одной клетке: курс меняется плавно
                {
                    vm.Heading = ship.Heading; vm.X = ship.X; vm.Y = ship.Y;
                    UpdateMarks();
                    RefreshSectors();
                    RefreshWeapons();
                    await Task.Delay(130);
                }
            }
            finally { IsMoving = false; }

            RefreshAll();
            int left = _battle.UnmovedCount(_battle.ActivePlayer);
            Status = $"{ship.Name}: манёвр завершён, курс {Dir.Name(ship.Heading)}."
                     + (left > 0 ? $" Выберите следующий корабль (N), ждут манёвра: {left}." : " Все корабли двигались — стреляйте или завершите ход (Space).");
        }

        void Emergency(int turn)
        {
            var ship = SelectedShip.Model;
            string error = _battle.TryEmergencyTurn(ship, turn);
            if (error != null) { Reject(error); return; }

            AddLog($"{ship.Name}: аварийный разворот на 90°, корпус −5. Курс {Dir.Name(ship.Heading)}.");
            PendingOption = null;
            RefreshAll();
            Status = "Аварийный разворот выполнен. Можно стрелять или выбрать другой корабль.";
        }

        // ------------------------------------------------------------------
        //  Огонь: в любой момент хода, каждое орудие — раз за ход
        // ------------------------------------------------------------------
        async Task FireAsync(WeaponViewModel wv)
        {
            var shooter = wv.Ship;
            var shooterVm = Vm(shooter);

            ShotResult result;
            Ship target = null;
            int ax = 0, ay = 0;
            bool atRock = TargetCell != null;
            if (atRock)
            {
                ax = TargetCell.X; ay = TargetCell.Y;
                result = _battle.FireAtAsteroid(shooter, wv.Model, ax, ay);
            }
            else
            {
                target = Target?.Model;
                if (target == null) { Reject("Цель не выбрана."); return; }
                result = _battle.Fire(shooter, wv.Model, target, _rng);
            }
            if (result.Status != WeaponStatus.Ready) { Reject("Выстрел невозможен: " + wv.StatusText + "."); RefreshWeapons(); return; }

            IsFiring = true;
            BeamViewModel beam = null;
            try
            {
                RefreshWeapons();       // кнопки блокируются на время анимации выстрела
                RefreshSectors();       // использованное орудие бледнеет
                double tx = atRock ? (ax + 0.5) * CellSize : (target.CenterX + 0.5) * CellSize;
                double ty = atRock ? (ay + 0.5) * CellSize : (target.CenterY + 0.5) * CellSize;
                beam = new BeamViewModel
                {
                    X1 = (shooter.CenterX + 0.5) * CellSize, Y1 = (shooter.CenterY + 0.5) * CellSize,
                    X2 = tx, Y2 = ty,
                    Stroke = result.Hit ? ArcColors.Stroke(wv.Model.Arc) : "#8A8574",
                    Thickness = result.Hit ? 3.5 : 1.5,
                };
                Beams.Add(beam);
                _sound.Fire();
                await Task.Delay(240);

                if (atRock)
                {
                    _sound.Hit();
                    string what = result.Destroyed ? "астероид разрушен!" : $"осталось {result.AsteroidHpLeft}/{Battle.AsteroidMaxHp}";
                    AddLog($"{shooter.Name}: «{wv.Name}» → астероид ({ax},{ay}): урон {result.HullDamage}, {what}");
                    Status = result.Destroyed ? "Астероид разрушен — путь и линия огня свободны." : $"Астероид повреждён: {what}.";
                }
                else if (result.Hit)
                {
                    _sound.Hit();
                    string side = WeaponViewModel.ArcName(result.ShieldSide);
                    AddLog($"{shooter.Name}: «{wv.Name}» → {target.Name}, попадание ({result.Chance}%): щит ({side}) −{result.ShieldDamage}, корпус −{result.HullDamage}.");
                    Status = $"Попадание по {target.Name}! Щит ({side}) −{result.ShieldDamage}, корпус −{result.HullDamage}.";
                    if (result.Destroyed) AddLog($"★ {target.Name} уничтожен!");
                    Vm(target).Sync();
                }
                else
                {
                    _sound.Miss();
                    AddLog($"{shooter.Name}: «{wv.Name}» → {target.Name}, промах ({result.Chance}%).");
                    Status = "Промах!";
                }
                await Task.Delay(280);
            }
            finally
            {
                if (beam != null) Beams.Remove(beam);
                IsFiring = false;
            }

            if (_battle.IsFinished) { ShowResult(); return; }
            RefreshAll();
            if (!atRock && result.Destroyed) Status = $"{target.Name} уничтожен! Цель сменена на ближайшего врага.";
        }

        void OnFireFailed(Exception ex)
        {
            IsFiring = false;
            Beams.Clear();
            Reject("Ошибка выстрела: " + ex.Message);
            try { RefreshAll(); } catch { /* интерфейс обновится при следующем действии */ }
        }

        // ------------------------------------------------------------------
        //  Конец хода и конец боя
        // ------------------------------------------------------------------
        void EndTurn()
        {
            string error = _battle.TryEndTurn();
            if (error != null) { Reject(error); return; }

            if (_battle.IsFinished) { ShowResult(); return; }
            AddLog($"— Ход переходит к игроку {_battle.ActivePlayer + 1} ({FleetNames[_battle.ActivePlayer]}) —");
            SelectedShip = null; Target = null; TargetCell = null; PendingOption = null;
            RefreshAll();
            Status = TurnIntro();
        }

        void ShowResult()
        {
            IsGameOver = true;
            PendingOption = null;
            RefreshAll();
            Ghost.IsVisible = false;

            if (_battle.Winner >= 0)
            {
                int w = _battle.Winner;
                ResultText = $"ПОБЕДА\nИгрок {w + 1}: {FleetNames[w]}";
                var enemyFlag = _battle.Fleet(1 - w).First(s => s.IsFlagship);
                Status = enemyFlag.IsAlive
                    ? $"Раунды закончились — победа по очкам: {FleetNames[w]}."
                    : $"Флагман противника ({enemyFlag.Name}) уничтожен! Победил игрок {w + 1}.";
            }
            else
            {
                ResultText = "НИЧЬЯ";
                Status = "Раунды закончились, силы равны — ничья.";
            }
            AddLog(Status);
            TurnText = "БОЙ ОКОНЧЕН";
            _sound.Victory();
        }

        void AddLog(string text)
        {
            Log.Insert(0, text);
            while (Log.Count > 80) Log.RemoveAt(Log.Count - 1);
        }
    }
}
