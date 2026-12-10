// ============================================================================
//  MODEL: правила боя. Никаких ссылок на WPF/ReactiveUI — только чистая логика.
//
//  Правила (по мотивам космических боёв Warhammer 40,000: Rogue Trader, упрощённо):
//    1. У каждого игрока флот: флагман (длина 2 клетки) и два малых корабля (1 клетка).
//    2. В свой ход каждый корабль обязан сделать МАНЁВР: корабль не может стоять на месте.
//    3. Манёвр = обязательный ПРЯМОЙ участок (первые MinStraight клеток перед носом),
//       затем по желанию игрока — ещё прямо, либо ПЛАВНЫЙ ПОВОРОТ влево/вправо
//       (корабль заворачивает по 45° за клетку) и немного движения по новому курсу.
//    4. Стрелять можно В ЛЮБОЙ МОМЕНТ своего хода: до манёвра, во время него и после.
//       Каждое орудие стреляет не чаще одного раза за ход.
//    5. У каждого орудия есть треугольный СЕКТОР обстрела (направление, раствор, дальность).
//    6. Щиты разделены на 4 стороны; попадание гасится щитом той стороны, откуда стреляли.
//    7. Астероиды можно разрушать огнём орудий — это открывает проходы и линии огня.
//    8. Победа — уничтожить вражеский флагман. Через MaxRounds раундов — победа по очкам или ничья.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace VoidCommand.Models
{
    public enum Arc { Prow = 0, Starboard = 1, Aft = 2, Port = 3 }

    public enum WeaponStatus { Ready, OutOfArc, OutOfRange, NoLineOfFire, Used, NoTarget, NotYourTurn }

    /// <summary>8 направлений: 0 = север (вверх), далее по часовой стрелке.</summary>
    public static class Dir
    {
        static readonly int[] Xs = { 0, 1, 1, 1, 0, -1, -1, -1 };
        static readonly int[] Ys = { -1, -1, 0, 1, 1, 1, 0, -1 };
        static readonly string[] Names = { "С", "СВ", "В", "ЮВ", "Ю", "ЮЗ", "З", "СЗ" };

        public static int Norm(int d) => ((d % 8) + 8) % 8;
        public static int VX(int d) => Xs[Norm(d)];
        public static int VY(int d) => Ys[Norm(d)];
        public static double AngleRad(int d) => Math.Atan2(VY(d), VX(d));
        public static string Name(int d) => Names[Norm(d)];
    }

    public sealed class Weapon
    {
        public string Name;
        public Arc Arc;                 // сторона борта (для названия и цвета)
        public double CenterDeg;        // центр сектора относительно курса: 0 нос, 90 правый борт, -90 левый, 180 корма
        public double HalfDeg;          // половина раствора сектора, градусы
        public int Range;               // дальность, клеток
        public int Damage;
        public int Accuracy;            // базовая точность, % (падает с дистанцией)
        public bool PierceShields;      // половина урона идёт мимо щитов
        public bool Used;               // уже стреляло в этом ходу
    }

    public sealed class Ship
    {
        public string Name, ClassName, Label;
        public int Owner;                              // 0 или 1 — индекс игрока
        public bool IsFlagship;
        public int Length = 1;                         // 1 или 2 клетки
        public int X, Y, Heading;                      // X,Y — клетка НОСА
        public int MaxHull, Hull;
        public int MaxShield;                          // максимум щита на каждой стороне
        public int ShieldRegen;                        // восстановление щита в начале хода
        public int[] Shields = new int[4];             // индекс = (int)Arc
        public int MinStraight, MaxStraight;           // прямой участок: обязательный минимум и максимум
        public int MaxTurn;                            // на сколько шагов по 45° корабль может плавно повернуть
        public int MaxTail;                            // сколько клеток после поворота по новому курсу
        public bool HasMoved;                          // манёвр в этом ходу уже выбран
        public Queue<(int X, int Y, int H)> MoveQueue = new Queue<(int X, int Y, int H)>();   // оставшиеся шаги манёвра
        public List<Weapon> Weapons = new List<Weapon>();

        public bool IsAlive => Hull > 0;
        public bool IsMoving => MoveQueue.Count > 0;

        /// <summary>Клетки, занятые кораблём (нос и далее корма).</summary>
        public IEnumerable<(int X, int Y)> Cells()
        {
            for (int i = 0; i < Length; i++)
                yield return (X - Dir.VX(Heading) * i, Y - Dir.VY(Heading) * i);
        }

        /// <summary>Геометрический центр корабля (в координатах клеток).</summary>
        public double CenterX => X - Dir.VX(Heading) * (Length - 1) / 2.0;
        public double CenterY => Y - Dir.VY(Heading) * (Length - 1) / 2.0;
    }

    /// <summary>Вариант манёвра: цепочка клеток (с курсом на каждом шаге).</summary>
    public sealed class MoveOption
    {
        public List<(int X, int Y, int H)> Steps { get; } = new List<(int X, int Y, int H)>();
        public int Straight;            // прямых клеток
        public int Turn;                // <0 влево, >0 вправо, в шагах по 45°
        public int Tail;                // клеток по новому курсу после поворота
        public (int X, int Y, int H) End => Steps[Steps.Count - 1];

        public string Describe()
        {
            if (Turn == 0) return $"прямо {Straight} кл.";
            string side = Turn < 0 ? "влево" : "вправо";
            return $"прямо {Straight} кл., затем плавный поворот {side} на {Math.Abs(Turn) * 45}°"
                   + (Tail > 0 ? $" и ещё {Tail} кл. по новому курсу" : "");
        }
    }

    public sealed class ShotResult
    {
        public Weapon Weapon;
        public WeaponStatus Status = WeaponStatus.Ready;   // не Ready => выстрел не состоялся
        public bool TargetIsAsteroid;
        public bool Hit;
        public int Chance;
        public Arc ShieldSide;
        public int ShieldDamage, HullDamage;
        public int AsteroidHpLeft;
        public bool Destroyed;
    }

    public sealed class Battle
    {
        public const int Width = 30, Height = 20, MaxRounds = 25, AsteroidMaxHp = 24;

        /// <summary>Порядок: игрок 1 (флагман, 2 эскорта), игрок 2 (флагман, 2 эскорта).</summary>
        public Ship[] Ships { get; }
        /// <summary>Астероиды: клетка → прочность. Разрушаются огнём.</summary>
        public Dictionary<(int X, int Y), int> Asteroids { get; } = new Dictionary<(int X, int Y), int>();
        public int ActivePlayer { get; private set; }
        public int Round { get; private set; } = 1;
        public bool IsFinished { get; private set; }
        /// <summary>Индекс победителя; -1 — бой не окончен или ничья.</summary>
        public int Winner { get; private set; } = -1;
        public bool IsDraw => IsFinished && Winner < 0;

        // Левая половина поля (правая получается зеркальным отражением)
        static readonly (int X, int Y)[] LeftHalf =
        {
            (9, 3), (10, 3), (10, 4), (8, 16), (9, 16), (9, 15), (12, 6), (13, 6), (12, 13), (13, 13),
            (6, 8), (6, 12), (11, 9), (11, 11), (14, 8), (14, 12), (14, 10),
        };

        public Battle()
        {
            Ships = new[]
            {
                // --- Имперский флот: крепкий, медленно поворачивает, мощное носовое копьё ---
                Make(0, "«Гнев Императора»", "Имперский крейсер", "★", true, 2, 4, 10, 2, 100, 20, 3, 3, 5, 1, 2,
                    W("Носовое копьё", Arc.Prow, 14, 18, 30, 85, true),
                    W("Левый борт", Arc.Port, 9, 42, 18, 80),
                    W("Правый борт", Arc.Starboard, 9, 42, 18, 80)),
                Make(0, "«Страж-1»", "Имперский эсминец", "1", false, 1, 4, 6, 2, 30, 8, 2, 2, 5, 2, 2,
                    W("Носовая пушка", Arc.Prow, 9, 25, 12, 80),
                    W("Левая батарея", Arc.Port, 6, 40, 7, 80),
                    W("Правая батарея", Arc.Starboard, 6, 40, 7, 80)),
                Make(0, "«Страж-2»", "Имперский эсминец", "2", false, 1, 4, 14, 2, 30, 8, 2, 2, 5, 2, 2,
                    W("Носовая пушка", Arc.Prow, 9, 25, 12, 80),
                    W("Левая батарея", Arc.Port, 6, 40, 7, 80),
                    W("Правая батарея", Arc.Starboard, 6, 40, 7, 80)),

                // --- Флот Хаоса: быстрый, резко поворачивает, торпеды и кормовая турель ---
                Make(1, "«Ржавый Колокол»", "Фрегат Хаоса", "★", true, 2, 25, 10, 6, 70, 12, 2, 3, 6, 2, 2,
                    W("Носовые торпеды", Arc.Prow, 9, 22, 35, 70),
                    W("Левая батарея", Arc.Port, 10, 42, 14, 80),
                    W("Правая батарея", Arc.Starboard, 10, 42, 14, 80),
                    W("Кормовая турель", Arc.Aft, 7, 50, 10, 85)),
                Make(1, "«Падальщик-1»", "Корвет Хаоса", "1", false, 1, 25, 6, 6, 26, 6, 2, 3, 6, 2, 2,
                    W("Носовая пушка", Arc.Prow, 8, 25, 10, 80),
                    W("Левый залп", Arc.Port, 6, 40, 8, 80),
                    W("Правый залп", Arc.Starboard, 6, 40, 8, 80)),
                Make(1, "«Падальщик-2»", "Корвет Хаоса", "2", false, 1, 25, 14, 6, 26, 6, 2, 3, 6, 2, 2,
                    W("Носовая пушка", Arc.Prow, 8, 25, 10, 80),
                    W("Левый залп", Arc.Port, 6, 40, 8, 80),
                    W("Правый залп", Arc.Starboard, 6, 40, 8, 80)),
            };

            foreach (var (x, y) in LeftHalf)
            {
                Asteroids[(x, y)] = AsteroidMaxHp;
                Asteroids[(Width - 1 - x, y)] = AsteroidMaxHp;
            }
        }

        static Weapon W(string name, Arc arc, int range, double half, int dmg, int acc, bool pierce = false)
            => new Weapon
            {
                Name = name, Arc = arc, Range = range, HalfDeg = half, Damage = dmg, Accuracy = acc, PierceShields = pierce,
                CenterDeg = arc == Arc.Prow ? 0 : (arc == Arc.Starboard ? 90 : (arc == Arc.Aft ? 180 : -90)),
            };

        static Ship Make(int owner, string name, string cls, string label, bool flagship, int length, int x, int y, int heading,
                         int hull, int shield, int regen, int minStraight, int maxStraight, int maxTurn, int maxTail,
                         params Weapon[] weapons)
        {
            var s = new Ship
            {
                Owner = owner, Name = name, ClassName = cls, Label = label, IsFlagship = flagship, Length = length,
                X = x, Y = y, Heading = heading, MaxHull = hull, Hull = hull,
                MaxShield = shield, ShieldRegen = regen,
                MinStraight = minStraight, MaxStraight = maxStraight, MaxTurn = maxTurn, MaxTail = maxTail,
            };
            for (int i = 0; i < 4; i++) s.Shields[i] = shield;
            s.Weapons.AddRange(weapons);
            return s;
        }

        // ------------------------------------------------------------------
        //  Выборки
        // ------------------------------------------------------------------
        public IEnumerable<Ship> Fleet(int owner) => Ships.Where(s => s.Owner == owner);
        public Ship AtCell(int x, int y) => Ships.FirstOrDefault(s => s.IsAlive && s.Cells().Contains((x, y)));
        public IEnumerable<Ship> Enemies(Ship s) => Ships.Where(o => o.Owner != s.Owner && o.IsAlive);
        public Ship NearestEnemy(Ship s) => Enemies(s).OrderBy(o => Distance(s, o)).FirstOrDefault();
        public int UnmovedCount(int owner) => Fleet(owner).Count(s => s.IsAlive && !s.HasMoved);
        public bool HasAsteroid(int x, int y) => Asteroids.ContainsKey((x, y));

        // ------------------------------------------------------------------
        //  Геометрия
        // ------------------------------------------------------------------
        public static bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public bool IsBlocked(int x, int y, Ship mover)
            => !Inside(x, y) || Asteroids.ContainsKey((x, y))
               || Ships.Any(o => o != mover && o.IsAlive && o.Cells().Contains((x, y)));

        public static double Distance(Ship a, Ship b)
        {
            double dx = b.CenterX - a.CenterX, dy = b.CenterY - a.CenterY;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        static double NormAngle(double a)
        {
            while (a > Math.PI) a -= 2 * Math.PI;
            while (a <= -Math.PI) a += 2 * Math.PI;
            return a;
        }

        /// <summary>Угол на точку относительно курса корабля в градусах: 0 = прямо, + = вправо (по часовой).</summary>
        static double RelativeDegrees(Ship s, double tx, double ty)
            => NormAngle(Math.Atan2(ty - s.CenterY, tx - s.CenterX) - Dir.AngleRad(s.Heading)) * 180.0 / Math.PI;

        /// <summary>С какой стороны корабля находится точка (для выбора щита). Однозначно.</summary>
        public static Arc SideOf(Ship s, double tx, double ty)
        {
            double deg = RelativeDegrees(s, tx, ty), a = Math.Abs(deg);
            if (a <= 45.0001) return Arc.Prow;
            if (a >= 134.9999) return Arc.Aft;
            return deg > 0 ? Arc.Starboard : Arc.Port;
        }

        /// <summary>Попадает ли точка в сектор обстрела орудия (границы включены).</summary>
        static bool InArc(Ship s, Weapon w, double tx, double ty)
        {
            double rel = RelativeDegrees(s, tx, ty);
            double diff = Math.Abs(NormAngle((rel - w.CenterDeg) * Math.PI / 180.0)) * 180.0 / Math.PI;
            return diff <= w.HalfDeg + 0.001;
        }

        /// <summary>Свободна ли линия огня: астероиды перекрывают её (кроме клетки самой цели).</summary>
        bool LineClear(Ship s, double tx, double ty, Ship targetShip, int ax, int ay)
        {
            double sx = s.CenterX, sy = s.CenterY, dx = tx - sx, dy = ty - sy;
            int steps = (int)(Math.Sqrt(dx * dx + dy * dy) * 6);
            for (int i = 1; i < steps; i++)
            {
                double t = i / (double)steps;
                int cx = (int)Math.Round(sx + dx * t, MidpointRounding.AwayFromZero);
                int cy = (int)Math.Round(sy + dy * t, MidpointRounding.AwayFromZero);
                if (cx == ax && cy == ay) continue;
                if (s.Cells().Contains((cx, cy))) continue;
                if (targetShip != null && targetShip.Cells().Contains((cx, cy))) continue;
                if (Asteroids.ContainsKey((cx, cy))) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------
        //  Манёвр: обязательный прямой участок + необязательный плавный поворот
        // ------------------------------------------------------------------
        string CheckActor(Ship s)
        {
            if (IsFinished) return "Бой окончен.";
            if (s == null || !s.IsAlive) return "Корабль уничтожен.";
            if (s.Owner != ActivePlayer) return "Сейчас ход другого игрока.";
            return null;
        }

        /// <summary>Все допустимые манёвры корабля (с разными конечными клетками).</summary>
        public List<MoveOption> GetMoveOptions(Ship s)
        {
            var result = new List<MoveOption>();
            var seen = new HashSet<(int, int)>();
            int h = s.Heading;

            // свободная прямая перед носом, не дальше MaxStraight
            var straight = new List<(int X, int Y, int H)>();
            int cx = s.X, cy = s.Y;
            for (int i = 1; i <= s.MaxStraight; i++)
            {
                cx += Dir.VX(h); cy += Dir.VY(h);
                if (IsBlocked(cx, cy, s)) break;
                straight.Add((cx, cy, h));
            }

            for (int sLen = s.MinStraight; sLen <= straight.Count; sLen++)
            {
                // 1) только прямо
                var o = new MoveOption { Straight = sLen };
                o.Steps.AddRange(straight.Take(sLen));
                if (seen.Add((o.End.X, o.End.Y))) result.Add(o);

                // 2) прямо, затем плавный поворот на t шагов по 45° и tail клеток по новому курсу
                for (int d = -1; d <= 1; d += 2)
                    for (int t = 1; t <= s.MaxTurn; t++)
                        for (int tail = 0; tail <= s.MaxTail; tail++)
                        {
                            var opt = new MoveOption { Straight = sLen, Turn = d * t, Tail = tail };
                            opt.Steps.AddRange(straight.Take(sLen));
                            int x = opt.End.X, y = opt.End.Y;
                            bool ok = true;

                            for (int i = 1; i <= t && ok; i++)             // сам поворот: по клетке на каждые 45°
                            {
                                int hh = Dir.Norm(h + d * i);
                                x += Dir.VX(hh); y += Dir.VY(hh);
                                if (IsBlocked(x, y, s)) ok = false; else opt.Steps.Add((x, y, hh));
                            }
                            int fh = Dir.Norm(h + d * t);
                            for (int i = 0; i < tail && ok; i++)           // движение по новому курсу
                            {
                                x += Dir.VX(fh); y += Dir.VY(fh);
                                if (IsBlocked(x, y, s)) ok = false; else opt.Steps.Add((x, y, fh));
                            }
                            if (!ok) continue;
                            if (seen.Add((opt.End.X, opt.End.Y))) result.Add(opt);
                        }
            }
            return result;
        }

        /// <summary>Начать манёвр: проверяет правила и ставит шаги в очередь. null — успех.</summary>
        public string BeginMove(Ship s, MoveOption option)
        {
            string e = CheckActor(s);
            if (e != null) return e;
            if (s.HasMoved) return "Этот корабль уже выполнил манёвр в этом ходу.";
            if (option == null) return "Сначала выберите конечную клетку манёвра.";

            var valid = GetMoveOptions(s).FirstOrDefault(o => o.End.X == option.End.X && o.End.Y == option.End.Y);
            if (valid == null) return "Путь закрыт: астероид, корабль или край карты.";

            s.MoveQueue.Clear();
            foreach (var st in valid.Steps) s.MoveQueue.Enqueue(st);
            s.HasMoved = true;
            return null;
        }

        /// <summary>Сделать один шаг манёвра. false — манёвр закончен.</summary>
        public bool StepMove(Ship s)
        {
            if (s.MoveQueue.Count == 0) return false;
            var st = s.MoveQueue.Dequeue();
            s.X = st.X; s.Y = st.Y; s.Heading = st.H;
            return true;
        }

        /// <summary>Аварийный разворот на 90° на месте — только если лететь некуда. Стоит 5 единиц корпуса.</summary>
        public string TryEmergencyTurn(Ship s, int turn)
        {
            string e = CheckActor(s);
            if (e != null) return e;
            if (s.HasMoved) return "Этот корабль уже выполнил манёвр в этом ходу.";
            if (GetMoveOptions(s).Count > 0) return "Обычный манёвр возможен — аварийный разворот не нужен.";
            s.Heading = Dir.Norm(s.Heading + (turn < 0 ? -2 : 2));
            s.Hull = Math.Max(1, s.Hull - 5);
            s.HasMoved = true;
            return null;
        }

        // ------------------------------------------------------------------
        //  Огонь: в любой момент своего хода, каждое орудие — раз за ход
        // ------------------------------------------------------------------
        bool CanAct(Ship s) => !IsFinished && s != null && s.IsAlive && s.Owner == ActivePlayer;

        WeaponStatus Check(Ship s, Weapon w, double tx, double ty, Ship targetShip, int ax, int ay)
        {
            double dx = tx - s.CenterX, dy = ty - s.CenterY;
            if (Math.Sqrt(dx * dx + dy * dy) > w.Range + 0.0001) return WeaponStatus.OutOfRange;
            if (!InArc(s, w, tx, ty)) return WeaponStatus.OutOfArc;
            if (!LineClear(s, tx, ty, targetShip, ax, ay)) return WeaponStatus.NoLineOfFire;
            return WeaponStatus.Ready;
        }

        public WeaponStatus GetWeaponStatus(Ship s, Weapon w, Ship target)
        {
            if (!CanAct(s)) return WeaponStatus.NotYourTurn;
            if (w.Used) return WeaponStatus.Used;
            if (target == null || !target.IsAlive || target.Owner == s.Owner) return WeaponStatus.NoTarget;
            return Check(s, w, target.CenterX, target.CenterY, target, -1, -1);
        }

        public WeaponStatus GetWeaponStatusAtAsteroid(Ship s, Weapon w, int ax, int ay)
        {
            if (!CanAct(s)) return WeaponStatus.NotYourTurn;
            if (w.Used) return WeaponStatus.Used;
            if (!HasAsteroid(ax, ay)) return WeaponStatus.NoTarget;
            return Check(s, w, ax, ay, null, ax, ay);
        }

        public ShotResult Fire(Ship s, Weapon w, Ship target, Random rng)
        {
            var status = GetWeaponStatus(s, w, target);
            var r = new ShotResult { Weapon = w, Status = status };
            if (status != WeaponStatus.Ready) return r;

            w.Used = true;
            r.Chance = Math.Max(10, w.Accuracy - (int)Math.Round(Distance(s, target) * 2));   // −2% за клетку
            r.Hit = rng.Next(100) < r.Chance;
            if (!r.Hit) return r;

            r.ShieldSide = SideOf(target, s.CenterX, s.CenterY);   // щит той стороны цели, откуда стреляли
            int direct = w.PierceShields ? w.Damage / 2 : 0;
            int rest = w.Damage - direct;
            int absorbed = Math.Min(target.Shields[(int)r.ShieldSide], rest);
            target.Shields[(int)r.ShieldSide] -= absorbed;
            rest -= absorbed;
            r.ShieldDamage = absorbed;
            r.HullDamage = direct + rest;
            target.Hull -= r.HullDamage;

            if (target.Hull <= 0)
            {
                target.Hull = 0;
                r.Destroyed = true;
                target.MoveQueue.Clear();
                if (target.IsFlagship) { IsFinished = true; Winner = s.Owner; }   // флагман погиб — бой окончен
            }
            return r;
        }

        /// <summary>Огонь по астероиду: попадание всегда, урон снижает его прочность.</summary>
        public ShotResult FireAtAsteroid(Ship s, Weapon w, int ax, int ay)
        {
            var status = GetWeaponStatusAtAsteroid(s, w, ax, ay);
            var r = new ShotResult { Weapon = w, Status = status, TargetIsAsteroid = true };
            if (status != WeaponStatus.Ready) return r;

            w.Used = true;
            r.Hit = true;
            r.Chance = 100;
            int hp = Asteroids[(ax, ay)] - w.Damage;
            r.HullDamage = w.Damage;
            if (hp <= 0) { Asteroids.Remove((ax, ay)); r.Destroyed = true; r.AsteroidHpLeft = 0; }
            else { Asteroids[(ax, ay)] = hp; r.AsteroidHpLeft = hp; }
            return r;
        }

        // ------------------------------------------------------------------
        //  Смена хода
        // ------------------------------------------------------------------
        public string TryEndTurn()
        {
            if (IsFinished) return "Бой окончен.";
            var moving = Fleet(ActivePlayer).FirstOrDefault(s => s.IsAlive && s.IsMoving);
            if (moving != null) return $"{moving.Name} ещё выполняет манёвр — дождитесь его окончания.";
            var idle = Fleet(ActivePlayer).FirstOrDefault(s => s.IsAlive && !s.HasMoved);
            if (idle != null) return $"{idle.Name} ещё не двигался: останавливаться нельзя! Выполните манёвр.";

            ActivePlayer = 1 - ActivePlayer;
            if (ActivePlayer == 0)
            {
                Round++;
                if (Round > MaxRounds) { FinishByPoints(); return null; }
            }

            foreach (var s in Fleet(ActivePlayer).Where(x => x.IsAlive))
            {
                s.HasMoved = false;
                s.MoveQueue.Clear();
                foreach (var w in s.Weapons) w.Used = false;
                for (int i = 0; i < 4; i++) s.Shields[i] = Math.Min(s.MaxShield, s.Shields[i] + s.ShieldRegen);
            }
            return null;
        }

        double Score(int owner) => Fleet(owner).Where(s => s.IsAlive).Sum(s => s.Hull * 2.0 + s.Shields.Sum() * 0.5);

        void FinishByPoints()
        {
            IsFinished = true;
            Round = MaxRounds;
            double a = Score(0), b = Score(1);
            Winner = Math.Abs(a - b) < 1 ? -1 : (a > b ? 0 : 1);
        }
    }
}
