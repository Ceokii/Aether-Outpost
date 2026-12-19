using System.Collections;
using AetherOutpost.Core;
using UnityEngine;
using UnityEngine.Events;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Условие победы (Module 6.2): «Фото сделано» == n.
    /// • Все заспавненные призраки мгновенно погибают, спавн останавливается (делает EnemySpawner).
    /// • Ровно 3.0 с ожидания.
    /// • GameManager.CompleteCurrentLevel(): состояние Victory, открытие следующего уровня,
    ///   замедление музыки через AudioMixer (MusicPitch).
    /// • За 0.5 с проявляется размытый экран «Расследование завершено» с кнопками «Далее» и «В Меню».
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VictoryController : MonoBehaviour
    {
        public const float VictoryScreenDelay = 3.0f;

        [SerializeField] private EnemySpawner enemySpawner;
        [SerializeField] private EndScreenController endScreen;
        [SerializeField] private UnityEvent onVictory = new UnityEvent();

        private bool triggered;

        private void OnEnable()
        {
            if (enemySpawner != null)
            {
                enemySpawner.TargetReached += OnTargetReached;
            }
        }

        private void OnDisable()
        {
            if (enemySpawner != null)
            {
                enemySpawner.TargetReached -= OnTargetReached;
            }
        }

        private void OnTargetReached()
        {
            if (triggered)
            {
                return;
            }

            triggered = true;
            StartCoroutine(VictorySequence());
        }

        private IEnumerator VictorySequence()
        {
            yield return new WaitForSeconds(VictoryScreenDelay);

            GameManager gm = GameManager.Instance;
            if (gm != null)
            {
                // Если игрок поставил паузу во время ожидания, CompleteCurrentLevel сам её снимет.
                gm.CompleteCurrentLevel();
            }

            if (endScreen != null)
            {
                endScreen.ShowVictory();
            }
            else
            {
                Debug.LogError("[VictoryController] Не назначен EndScreenController — экран победы не показан.", this);
            }

            onVictory.Invoke();
        }
    }
}
