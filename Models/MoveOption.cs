using System;
using System.Collections.Generic;

namespace VoidCommand.Models
{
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
}
