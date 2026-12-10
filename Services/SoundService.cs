// ============================================================================
//  SERVICES: звуковой отклик. ViewModel знает только интерфейс ISoundService,
//  а реализация (WPF) подставляется во View — так сохраняется чистота MVVM.
//  Звуки синтезируются в памяти (без внешних файлов и библиотек).
// ============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Media;

namespace VoidCommand.Services
{
    public interface ISoundService
    {
        void Invalid();    // недопустимое действие
        void Move();       // маневр
        void Fire();       // выстрел
        void Hit();        // попадание
        void Miss();       // промах
        void Victory();    // конец боя
    }

    public sealed class WpfSoundService : ISoundService
    {
        const int SR = 22050;
        readonly Dictionary<string, byte[]> clips = new Dictionary<string, byte[]>();

        public WpfSoundService()
        {
            var rnd = new Random(7);

            clips["fire"] = Make(0.28, (t, n) =>
                Math.Sin(2 * Math.PI * (1400 * t - 2000 * t * t)) * Math.Exp(-t * 7) * 0.6);

            double lp = 0;
            clips["hit"] = Make(0.45, (t, n) =>
            {
                lp += 0.18 * ((rnd.NextDouble() * 2 - 1) - lp);
                return (lp * 2.2 + Math.Sin(2 * Math.PI * 70 * t) * 0.9) * Math.Exp(-t * 7) * 0.7;
            });

            double lp2 = 0;
            clips["miss"] = Make(0.22, (t, n) =>
            {
                lp2 += 0.4 * ((rnd.NextDouble() * 2 - 1) - lp2);
                return lp2 * Math.Sin(Math.PI * t / 0.22) * 0.35;
            });

            double lp3 = 0;
            clips["move"] = Make(0.5, (t, n) =>
            {
                lp3 += 0.05 * ((rnd.NextDouble() * 2 - 1) - lp3);
                double env = Math.Sin(Math.PI * t / 0.5);
                return (Math.Sin(2 * Math.PI * 58 * t) * 0.5 + lp3 * 3) * env * 0.5;
            });

            clips["victory"] = Make(0.6, (t, n) =>
            {
                double f = t < 0.2 ? 392 : (t < 0.4 ? 523 : 659);
                return Math.Sin(2 * Math.PI * f * t) * 0.45 * (1 - (t % 0.2) / 0.25);
            });
        }

        public void Invalid() => SystemSounds.Beep.Play();
        public void Move() => Play("move");
        public void Fire() => Play("fire");
        public void Hit() => Play("hit");
        public void Miss() => Play("miss");
        public void Victory() => Play("victory");

        void Play(string key)
        {
            try { new SoundPlayer(new MemoryStream(clips[key])).Play(); }
            catch { /* звук не критичен для игры */ }
        }

        static byte[] Make(double seconds, Func<double, int, double> f)
        {
            int n = (int)(seconds * SR);
            var ms = new MemoryStream();
            using (var bw = new BinaryWriter(ms, System.Text.Encoding.ASCII, true))
            {
                int dataLen = n * 2;
                bw.Write(new[] { 'R', 'I', 'F', 'F' }); bw.Write(36 + dataLen);
                bw.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
                bw.Write(16); bw.Write((short)1); bw.Write((short)1); bw.Write(SR); bw.Write(SR * 2); bw.Write((short)2); bw.Write((short)16);
                bw.Write(new[] { 'd', 'a', 't', 'a' }); bw.Write(dataLen);
                for (int i = 0; i < n; i++)
                {
                    double v = Math.Max(-1, Math.Min(1, f(i / (double)SR, i)));
                    bw.Write((short)(v * 30000));
                }
            }
            return ms.ToArray();
        }
    }
}
