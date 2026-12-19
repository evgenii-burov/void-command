using System;

namespace VoidCommand.Models
{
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
}
