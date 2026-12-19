using System;
using System.Collections.Generic;
using UnityEngine;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Показ / скрытие UI-объектов с анимацией кнопок (UIButtonAppear).
    ///  • Show(go)  — включает объект; кнопки внутри сами проигрывают появление (OnEnable).
    ///               Если объект как раз исчезал — исчезновение отменяется и кнопки появляются обратно.
    ///  • Hide(go)  — кнопки внутри проигрывают исчезновение, и только ПОСЛЕ его окончания объект выключается.
    ///               Если внутри нет UIButtonAppear — выключается сразу.
    ///  • UIPanelFade на объекте (или внутри) — плавное затухание остального содержимого; Hide ждёт и его.
    ///  • instant   — мгновенно, без анимации (начальная настройка сцены).
    /// Используется вместо SetActive во всех скриптах меню и HUD.
    /// </summary>
    public static class UIVisibility
    {
        private static readonly Dictionary<int, int> Versions = new Dictionary<int, int>();

        public static void SetVisible(GameObject go, bool visible, bool instant = false, Action onComplete = null)
        {
            if (visible)
            {
                Show(go, instant);
                onComplete?.Invoke();
            }
            else
            {
                Hide(go, instant, onComplete);
            }
        }

        public static void Show(GameObject go, bool instant = false)
        {
            if (go == null)
            {
                return;
            }

            BumpVersion(go);

            if (!go.activeSelf)
            {
                go.SetActive(true);
                return;
            }

            // Объект активен: если он исчезал — разворачиваем анимацию обратно.
            UIButtonAppear[] appears = go.GetComponentsInChildren<UIButtonAppear>(false);
            for (int i = 0; i < appears.Length; i++)
            {
                if (appears[i].IsHiding)
                {
                    appears[i].PlayShow();
                }
            }

            UIPanelFade[] fades = go.GetComponentsInChildren<UIPanelFade>(false);
            for (int i = 0; i < fades.Length; i++)
            {
                if (fades[i].IsHiding)
                {
                    fades[i].PlayShow();
                }
            }
        }

        public static void Hide(GameObject go, bool instant = false, Action onHidden = null)
        {
            if (go == null)
            {
                onHidden?.Invoke();
                return;
            }

            int version = BumpVersion(go);

            if (!go.activeSelf)
            {
                onHidden?.Invoke();
                return;
            }

            UIButtonAppear[] appears = instant || !go.activeInHierarchy
                ? Array.Empty<UIButtonAppear>()
                : go.GetComponentsInChildren<UIButtonAppear>(false);

            UIPanelFade[] fades = instant || !go.activeInHierarchy
                ? Array.Empty<UIPanelFade>()
                : go.GetComponentsInChildren<UIPanelFade>(false);

            if (appears.Length == 0 && fades.Length == 0)
            {
                go.SetActive(false);
                onHidden?.Invoke();
                return;
            }

            int remaining = appears.Length + fades.Length;
            bool finished = false;

            Action onPartDone = () =>
            {
                remaining--;
                if (finished || remaining > 0 || GetVersion(go) != version)
                {
                    return;
                }

                finished = true;

                if (go != null)
                {
                    go.SetActive(false);
                }

                onHidden?.Invoke();
            };

            for (int i = 0; i < appears.Length; i++)
            {
                appears[i].PlayHide(onPartDone);
            }

            for (int i = 0; i < fades.Length; i++)
            {
                fades[i].PlayHide(onPartDone);
            }
        }

        /// <summary>Объект активен и не находится в процессе исчезновения.</summary>
        public static bool IsShown(GameObject go)
        {
            if (go == null || !go.activeSelf)
            {
                return false;
            }

            UIButtonAppear[] appears = go.GetComponentsInChildren<UIButtonAppear>(false);
            for (int i = 0; i < appears.Length; i++)
            {
                if (appears[i].IsHiding)
                {
                    return false;
                }
            }

            UIPanelFade[] fades = go.GetComponentsInChildren<UIPanelFade>(false);
            for (int i = 0; i < fades.Length; i++)
            {
                if (fades[i].IsHiding)
                {
                    return false;
                }
            }

            return true;
        }

        private static int BumpVersion(GameObject go)
        {
            int id = go.GetInstanceID();
            Versions.TryGetValue(id, out int version);
            version++;
            Versions[id] = version;
            return version;
        }

        private static int GetVersion(GameObject go)
        {
            if (go == null)
            {
                return -1;
            }

            Versions.TryGetValue(go.GetInstanceID(), out int version);
            return version;
        }
    }
}
