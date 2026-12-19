using System.Collections;
using AetherOutpost.Core;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Type A — Normal (Module 4.3):
    /// HP = 1 (одна вспышка); после приземления (1.0 с) идёт по прямой к Девайсу ровно 10.0 с, затем атакует.
    /// </summary>
    public sealed class NormalEnemy : EnemyBase
    {
        public const int HitPoints = 1;
        public const float ApproachDuration = 10.0f;

        /// <summary>Скорость на данном поле, м/с.</summary>
        public float Speed => ApproachDistance / ApproachDuration;

        public override EnemyType Type => EnemyType.Normal;
        protected override int MaxHitPoints => HitPoints;

        protected override IEnumerator BehaviourRoutine()
        {
            yield return MoveRadially(SpawnRadius, AttackRadius, ApproachDuration);
        }
    }
}
