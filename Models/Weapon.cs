namespace VoidCommand.Models
{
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
}
