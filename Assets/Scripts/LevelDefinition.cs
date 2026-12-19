using System;
using UnityEngine;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Типы врагов из Module 4.3 ТЗ.
    /// </summary>
    public enum EnemyType
    {
        Normal = 0,
        Tough = 1,
        Spiral = 2
    }

    /// <summary>
    /// Данные одного уровня (Module 6.1 — Level Matrix).
    /// Сериализуется внутри GameManager и редактируется в инспекторе.
    /// </summary>
    [Serializable]
    public sealed class LevelDefinition
    {
        [SerializeField, Min(1)] private int levelNumber = 1;

        [Tooltip("n — количество фотографий, необходимое для победы.")]
        [SerializeField, Min(1)] private int targetPhotos = 7;

        [Tooltip("Сколько первых снимков идёт под эмбиент первой фазы (Music №8/№10/№12). Остальные — под №9/№11/№13.")]
        [SerializeField, Min(1)] private int firstPhasePhotos = 5;

        [Header("Spawn Interval (секунды)")]
        [SerializeField, Min(0.1f)] private float minSpawnInterval = 10f;
        [SerializeField, Min(0.1f)] private float maxSpawnInterval = 15f;

        [Header("Roster (сумма должна быть 100%)")]
        [SerializeField, Range(0, 100)] private int normalChancePercent = 100;
        [SerializeField, Range(0, 100)] private int toughChancePercent;
        [SerializeField, Range(0, 100)] private int spiralChancePercent;

        [Tooltip("Первый спавн уровня принудительно Normal (Level 2 и Level 3).")]
        [SerializeField] private bool forceFirstSpawnNormal;

        [Tooltip("Сколько врагов одного типа может появиться подряд (0 — без ограничения). Уровни 2–3: 2.")]
        [SerializeField, Min(0)] private int maxSameTypeInRow;

        [Tooltip("Сколько последних врагов уровня — гарантированно Spiral (0 — нет). Уровень 3: 2. " +
                 "На них не действует ограничение «подряд».")]
        [SerializeField, Min(0)] private int finalSpiralEnemies;

        [Header("Battery Spawn Interval (секунды)")]
        [SerializeField, Min(0.1f)] private float batteryMinSpawnInterval = 10f;
        [SerializeField, Min(0.1f)] private float batteryMaxSpawnInterval = 20f;

        [Header("Narrative UI Frame")]
        [SerializeField, TextArea(3, 10)] private string narrativeText = string.Empty;

        public int LevelNumber => levelNumber;
        public int TargetPhotos => targetPhotos;
        public int FirstPhasePhotos => firstPhasePhotos;
        public int LastPhasePhotos => targetPhotos - firstPhasePhotos;
        public float MinSpawnInterval => minSpawnInterval;
        public float MaxSpawnInterval => maxSpawnInterval;
        public int NormalChancePercent => normalChancePercent;
        public int ToughChancePercent => toughChancePercent;
        public int SpiralChancePercent => spiralChancePercent;
        public bool ForceFirstSpawnNormal => forceFirstSpawnNormal;
        public int MaxSameTypeInRow => maxSameTypeInRow;
        public int FinalSpiralEnemies => finalSpiralEnemies;
        public float BatteryMinSpawnInterval => batteryMinSpawnInterval;
        public float BatteryMaxSpawnInterval => batteryMaxSpawnInterval;
        public string NarrativeText => narrativeText;

        /// <summary>Замена сюжетного текста (тексты редактируются в инспекторе GameManager).</summary>
        public void SetNarrativeText(string text)
        {
            narrativeText = text ?? string.Empty;
        }

        public LevelDefinition()
        {
        }

        public LevelDefinition(
            int levelNumber,
            int targetPhotos,
            int firstPhasePhotos,
            float minSpawnInterval,
            float maxSpawnInterval,
            int normalChancePercent,
            int toughChancePercent,
            int spiralChancePercent,
            bool forceFirstSpawnNormal,
            int maxSameTypeInRow,
            int finalSpiralEnemies,
            float batteryMinSpawnInterval,
            float batteryMaxSpawnInterval,
            string narrativeText)
        {
            this.levelNumber = levelNumber;
            this.targetPhotos = targetPhotos;
            this.firstPhasePhotos = firstPhasePhotos;
            this.minSpawnInterval = minSpawnInterval;
            this.maxSpawnInterval = maxSpawnInterval;
            this.normalChancePercent = normalChancePercent;
            this.toughChancePercent = toughChancePercent;
            this.spiralChancePercent = spiralChancePercent;
            this.forceFirstSpawnNormal = forceFirstSpawnNormal;
            this.maxSameTypeInRow = maxSameTypeInRow;
            this.finalSpiralEnemies = finalSpiralEnemies;
            this.batteryMinSpawnInterval = batteryMinSpawnInterval;
            this.batteryMaxSpawnInterval = batteryMaxSpawnInterval;
            this.narrativeText = narrativeText;
        }

        /// <summary>
        /// Случайный интервал спавна врага в диапазоне [min; max].
        /// </summary>
        public float GetRandomSpawnInterval()
        {
            return UnityEngine.Random.Range(minSpawnInterval, maxSpawnInterval);
        }

        /// <summary>
        /// Случайный интервал спавна батарейки в диапазоне уровня [min; max].
        /// </summary>
        public float GetRandomBatterySpawnInterval()
        {
            return UnityEngine.Random.Range(batteryMinSpawnInterval, batteryMaxSpawnInterval);
        }

        /// <summary>
        /// Бросок типа врага по процентам ростера.
        /// Если это первый спавн и включён forceFirstSpawnNormal — всегда Normal (100%).
        /// </summary>
        public EnemyType RollEnemyType(bool isFirstSpawnOfLevel)
        {
            if (isFirstSpawnOfLevel && forceFirstSpawnNormal)
            {
                return EnemyType.Normal;
            }

            int totalWeight = normalChancePercent + toughChancePercent + spiralChancePercent;
            if (totalWeight <= 0)
            {
                return EnemyType.Normal;
            }

            int roll = UnityEngine.Random.Range(0, totalWeight);

            if (roll < normalChancePercent)
            {
                return EnemyType.Normal;
            }

            if (roll < normalChancePercent + toughChancePercent)
            {
                return EnemyType.Tough;
            }

            return EnemyType.Spiral;
        }

        /// <summary>
        /// Бросок типа по ростеру, исключая один тип (правило «не больше N одинаковых подряд»).
        /// Если у остальных типов нулевые шансы — возвращается исключённый тип.
        /// </summary>
        public EnemyType RollEnemyTypeExcluding(EnemyType excluded)
        {
            int normal = excluded == EnemyType.Normal ? 0 : normalChancePercent;
            int tough = excluded == EnemyType.Tough ? 0 : toughChancePercent;
            int spiral = excluded == EnemyType.Spiral ? 0 : spiralChancePercent;
            int total = normal + tough + spiral;

            if (total <= 0)
            {
                return excluded;
            }

            int roll = UnityEngine.Random.Range(0, total);
            if (roll < normal)
            {
                return EnemyType.Normal;
            }

            if (roll < normal + tough)
            {
                return EnemyType.Tough;
            }

            return EnemyType.Spiral;
        }

        /// <summary>
        /// Проверка корректности данных. Возвращает false и текст ошибки, если данные нарушают ТЗ.
        /// </summary>
        public bool Validate(out string error)
        {
            if (maxSpawnInterval < minSpawnInterval)
            {
                error = $"Level {levelNumber}: maxSpawnInterval ({maxSpawnInterval}) меньше minSpawnInterval ({minSpawnInterval}).";
                return false;
            }

            if (firstPhasePhotos < 1 || firstPhasePhotos >= targetPhotos)
            {
                error = $"Level {levelNumber}: firstPhasePhotos ({firstPhasePhotos}) должно быть от 1 до {targetPhotos - 1}.";
                return false;
            }

            if (batteryMaxSpawnInterval < batteryMinSpawnInterval)
            {
                error = $"Level {levelNumber}: batteryMaxSpawnInterval ({batteryMaxSpawnInterval}) меньше batteryMinSpawnInterval ({batteryMinSpawnInterval}).";
                return false;
            }

            int sum = normalChancePercent + toughChancePercent + spiralChancePercent;
            if (sum != 100)
            {
                error = $"Level {levelNumber}: сумма процентов ростера = {sum}%, должна быть 100%.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <summary>
        /// Матрица уровней: ТЗ (Module 6.1) + интервалы батареек по решению заказчика
        /// (L1: 10–20 с, L2: 8–16 с, L3: 6–12 с).
        /// </summary>
        public static LevelDefinition[] CreateDefaultMatrix()
        {
            return new[]
            {
                new LevelDefinition(
                    levelNumber: 1,
                    targetPhotos: 7,
                    firstPhasePhotos: 5,
                    minSpawnInterval: 10f,
                    maxSpawnInterval: 15f,
                    normalChancePercent: 100,
                    toughChancePercent: 0,
                    spiralChancePercent: 0,
                    forceFirstSpawnNormal: false,
                    maxSameTypeInRow: 0,
                    finalSpiralEnemies: 0,
                    batteryMinSpawnInterval: 10f,
                    batteryMaxSpawnInterval: 20f,
                    narrativeText:
                    "Жители заброшенного квартала жалуются на странные силуэты по ночам. " +
                    "Наш экспериментальный Девайс улавливает эфирные колебания и притягивает их источник. " +
                    "Установи Девайс, дождись гостей и задокументируй их вспышкой камеры."),

                new LevelDefinition(
                    levelNumber: 2,
                    targetPhotos: 11,
                    firstPhasePhotos: 8,
                    minSpawnInterval: 8f,
                    maxSpawnInterval: 12f,
                    normalChancePercent: 60,
                    toughChancePercent: 40,
                    spiralChancePercent: 0,
                    forceFirstSpawnNormal: true,
                    maxSameTypeInRow: 2,
                    finalSpiralEnemies: 0,
                    batteryMinSpawnInterval: 8f,
                    batteryMaxSpawnInterval: 16f,
                    narrativeText:
                    "Первые снимки подтвердили: сущности реальны. " +
                    "Но сигнал усилился, и среди них появились более стойкие особи — одной вспышки им мало. " +
                    "Продолжай расследование и не подпускай их к Девайсу."),

                new LevelDefinition(
                    levelNumber: 3,
                    targetPhotos: 19,
                    firstPhasePhotos: 12,
                    minSpawnInterval: 6f,
                    maxSpawnInterval: 9f,
                    normalChancePercent: 40,
                    toughChancePercent: 30,
                    spiralChancePercent: 30,
                    forceFirstSpawnNormal: true,
                    maxSameTypeInRow: 2,
                    finalSpiralEnemies: 2,
                    batteryMinSpawnInterval: 6f,
                    batteryMaxSpawnInterval: 12f,
                    narrativeText:
                    "Источник аномалии совсем рядом. Сущности стали хитрее: некоторые кружат вокруг Девайса, " +
                    "выжидая момент для рывка. Собери последние доказательства и заверши расследование.")
            };
        }
    }
}
