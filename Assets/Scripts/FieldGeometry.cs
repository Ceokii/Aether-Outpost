using UnityEngine;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Размеры одного игрового поля в метрах. Создаются до сканирования и не меняются
    /// до выгрузки сцены. Высоты, время и масштаб AR-якоря от радиуса не зависят.
    /// </summary>
    public sealed class FieldGeometry
    {
        public const float MinRadius = 1.5f;
        public const float BaseRadius = 3f;

        public float Radius { get; }
        public float Factor { get; }
        public Vector3 HorizontalScale { get; }

        public FieldGeometry(float radius)
        {
            Radius = float.IsNaN(radius) || float.IsInfinity(radius)
                ? BaseRadius
                : Mathf.Clamp(radius, MinRadius, BaseRadius);
            Factor = Radius / BaseRadius;
            HorizontalScale = new Vector3(Factor, 1f, Factor);
        }
    }
}
