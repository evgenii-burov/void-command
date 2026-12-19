namespace VoidCommand.Models
{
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
}
