using System.Collections.Generic;

namespace VoidCommand.Models
{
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
}
