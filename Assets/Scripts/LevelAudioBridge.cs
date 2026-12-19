using System.Collections;
using AetherOutpost.Core;
using UnityEngine;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Мост сцены ARGameplay → GameAudio (музыка уровня). Сам звуков не хранит — все треки назначены в GameAudio.
    ///  • сцена загрузилась      → Music №5 (ур. 1–2) / №6 (ур. 3) + постоянный эмбиент №7;
    ///  • начался геймплей        → эмбиент первой фазы снимков (№8 / №10 / №12);
    ///  • сделаны первые k фото   → эмбиент последних снимков (№9 / №11 / №13);
    ///  • у Девайса ровно 1 HP    → №14 (пока HP == 1);
    ///  • последний снимок        → №15;
    ///  • последний удар          → №16 (вся фоновая музыка уровня останавливается).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LevelAudioBridge : MonoBehaviour
    {
        [SerializeField] private ARPlacementManager placementManager;
        [SerializeField] private EnemySpawner enemySpawner;
        [SerializeField] private DeviceHealth deviceHealth;

        private GameAudio gameAudio;
        private LevelDefinition level;

        private void OnEnable()
        {
            if (placementManager != null) placementManager.GameplayStarted += OnGameplayStarted;

            if (enemySpawner != null)
            {
                enemySpawner.PhotosChanged += OnPhotosChanged;
                enemySpawner.TargetReached += OnTargetReached;
            }

            if (deviceHealth != null)
            {
                deviceHealth.HealthChanged += OnHealthChanged;
                deviceHealth.DeviceDestroyed += OnDeviceDestroyed;
            }
        }

        private void OnDisable()
        {
            if (placementManager != null) placementManager.GameplayStarted -= OnGameplayStarted;

            if (enemySpawner != null)
            {
                enemySpawner.PhotosChanged -= OnPhotosChanged;
                enemySpawner.TargetReached -= OnTargetReached;
            }

            if (deviceHealth != null)
            {
                deviceHealth.HealthChanged -= OnHealthChanged;
                deviceHealth.DeviceDestroyed -= OnDeviceDestroyed;
            }
        }

        private IEnumerator Start()
        {
            if (placementManager == null || enemySpawner == null || deviceHealth == null)
            {
                Debug.LogError("[LevelAudioBridge] Назначьте Placement Manager, Enemy Spawner и Device Health (объект ARSystems).", this);
            }

            // Ждём окончания загрузки сцены (Music №4 звучит во время загрузки).
            GameManager gm = GameManager.Instance;
            while (gm != null && gm.IsLoadingScene)
            {
                yield return null;
            }

            // Кадр, чтобы ARPlacementManager.Start определил активный уровень.
            yield return null;

            gameAudio = GameAudio.Instance;
            if (gameAudio == null)
            {
                Debug.LogWarning("[LevelAudioBridge] GameAudio не найден — добавьте компонент GameAudio на префаб GameManager.", this);
                yield break;
            }

            level = placementManager != null ? placementManager.ActiveLevel : null;
            int levelNumber = level != null ? level.LevelNumber : (gm != null ? gm.CurrentLevelNumber : 1);

            // Обычно всё уже загружено на экране загрузки (мгновенно). Нужна при прямом запуске сцены в редакторе.
            yield return gameAudio.PreloadLevelAudio(level, null);

            gameAudio.StartLevelMusic(levelNumber);
        }

        private void OnGameplayStarted()
        {
            if (gameAudio == null || level == null)
            {
                gameAudio = GameAudio.Instance;
                level = placementManager != null ? placementManager.ActiveLevel : null;
            }

            if (gameAudio != null && level != null)
            {
                gameAudio.StartPhotoPhase(level.LevelNumber, level.FirstPhasePhotos);
            }
        }

        private void OnPhotosChanged(int taken, int target)
        {
            if (gameAudio != null)
            {
                gameAudio.UpdatePhotoProgress(taken, target);
            }
        }

        private void OnTargetReached()
        {
            if (gameAudio != null)
            {
                gameAudio.OnLastPhoto();
            }
        }

        private void OnHealthChanged(int current, int max)
        {
            if (gameAudio != null)
            {
                gameAudio.SetDeviceCritical(current == 1);
            }
        }

        private void OnDeviceDestroyed()
        {
            if (gameAudio != null)
            {
                gameAudio.OnDeviceDestroyed();
            }
        }
    }
}
