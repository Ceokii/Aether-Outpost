using System.Collections.Generic;
using AetherOutpost.Core;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace AetherOutpost.EditorTools
{
    /// <summary>
    /// Применение UITheme (общий шрифт + вид кнопок) одним кликом:
    ///  • Aether Outpost → UI Theme → Apply To Open Scenes — все открытые сцены (включая выключенные объекты), с Undo;
    ///  • Aether Outpost → UI Theme → Apply To All Prefabs — все префабы проекта в папке Assets с текстами/кнопками.
    /// Используется первый найденный ассет UITheme (если их несколько — выводится предупреждение).
    /// </summary>
    public static class UIThemeTool
    {
        private const string MenuRoot = "Aether Outpost/UI Theme/";

        [MenuItem(MenuRoot + "Apply To Open Scenes")]
        private static void ApplyToOpenScenes()
        {
            UITheme theme = FindTheme();
            if (theme == null)
            {
                return;
            }

            int texts = 0;
            int buttons = 0;

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded)
                {
                    continue;
                }

                bool changed = false;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    changed |= ApplyToHierarchy(theme, root, true, ref texts, ref buttons);
                }

                if (changed)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                }
            }

            Debug.Log($"[UIThemeTool] Тема «{theme.name}» применена к открытым сценам: текстов — {texts}, кнопок — {buttons}. Не забудьте сохранить сцены (Ctrl+S).");
        }

        [MenuItem(MenuRoot + "Apply To All Prefabs")]
        private static void ApplyToAllPrefabs()
        {
            UITheme theme = FindTheme();
            if (theme == null)
            {
                return;
            }

            int texts = 0;
            int buttons = 0;
            int prefabs = 0;

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" });
            try
            {
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    EditorUtility.DisplayProgressBar("UI Theme", path, (float)i / guids.Length);

                    GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (asset == null)
                    {
                        continue;
                    }

                    // Быстрая проверка без загрузки содержимого: есть ли вообще UI.
                    if (asset.GetComponentInChildren<TMP_Text>(true) == null && asset.GetComponentInChildren<Button>(true) == null)
                    {
                        continue;
                    }

                    // Модели (FBX) и неизменяемые префабы пропускаем.
                    if (PrefabUtility.GetPrefabAssetType(asset) == PrefabAssetType.Model || PrefabUtility.IsPartOfImmutablePrefab(asset))
                    {
                        continue;
                    }

                    GameObject contents = PrefabUtility.LoadPrefabContents(path);
                    try
                    {
                        if (ApplyToHierarchy(theme, contents, false, ref texts, ref buttons))
                        {
                            PrefabUtility.SaveAsPrefabAsset(contents, path);
                            prefabs++;
                        }
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(contents);
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[UIThemeTool] Тема «{theme.name}» применена к префабам: {prefabs} шт., текстов — {texts}, кнопок — {buttons}.");
        }

        [MenuItem(MenuRoot + "Select Theme Asset")]
        private static void SelectTheme()
        {
            UITheme theme = FindTheme();
            if (theme != null)
            {
                Selection.activeObject = theme;
                EditorGUIUtility.PingObject(theme);
            }
        }

        private static UITheme FindTheme()
        {
            string[] guids = AssetDatabase.FindAssets("t:" + nameof(UITheme));
            if (guids.Length == 0)
            {
                EditorUtility.DisplayDialog("UI Theme",
                    "Ассет UITheme не найден.\nСоздайте его: Project → ПКМ → Create → Aether Outpost → UI Theme.", "OK");
                return null;
            }

            if (guids.Length > 1)
            {
                Debug.LogWarning($"[UIThemeTool] Найдено несколько UITheme ({guids.Length}) — используется первый: {AssetDatabase.GUIDToAssetPath(guids[0])}");
            }

            return AssetDatabase.LoadAssetAtPath<UITheme>(AssetDatabase.GUIDToAssetPath(guids[0]));
        }

        /// <summary>Применяет тему к объекту и всем потомкам. Возвращает true, если что-то изменено.</summary>
        private static bool ApplyToHierarchy(UITheme theme, GameObject root, bool recordUndo, ref int textCount, ref int buttonCount)
        {
            bool changed = false;
            var buttonTexts = new HashSet<TMP_Text>();

            foreach (Button button in root.GetComponentsInChildren<Button>(true))
            {
                foreach (TMP_Text label in button.GetComponentsInChildren<TMP_Text>(true))
                {
                    buttonTexts.Add(label);
                }

                if (ApplyToButton(theme, button, recordUndo))
                {
                    changed = true;
                    buttonCount++;
                }
            }

            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                bool isButtonLabel = buttonTexts.Contains(text);
                if (ApplyToText(theme, text, isButtonLabel, recordUndo))
                {
                    changed = true;
                    textCount++;
                }
            }

            return changed;
        }

        private static bool ApplyToText(UITheme theme, TMP_Text text, bool isButtonLabel, bool recordUndo)
        {
            bool needFont = theme.Font != null && text.font != theme.Font;

            bool applyColor = isButtonLabel ? theme.ApplyButtonTextColor : theme.ApplyTextColor;
            Color targetColor = isButtonLabel ? theme.ButtonTextColor : theme.TextColor;
            bool needColor = applyColor && text.color != targetColor;

            if (!needFont && !needColor)
            {
                return false;
            }

            if (recordUndo)
            {
                Undo.RecordObject(text, "Apply UI Theme");
            }

            if (needFont)
            {
                text.font = theme.Font;
                // Материал строго от нового шрифта, иначе атлас не совпадёт и буквы будут «квадратами».
                text.fontSharedMaterial = theme.Font.material;
            }

            if (needColor)
            {
                text.color = targetColor;
            }

            MarkModified(text, recordUndo);
            return true;
        }

        private static bool ApplyToButton(UITheme theme, Button button, bool recordUndo)
        {
            bool changed = false;

            if (theme.ApplyButtonColors)
            {
                ColorBlock colors = theme.BuildButtonColors();
                if (button.transition != Selectable.Transition.ColorTint || !button.colors.Equals(colors))
                {
                    if (recordUndo)
                    {
                        Undo.RecordObject(button, "Apply UI Theme");
                    }

                    button.transition = Selectable.Transition.ColorTint;
                    button.colors = colors;
                    MarkModified(button, recordUndo);
                    changed = true;
                }
            }

            if (theme.ButtonSprite != null && button.targetGraphic is Image image)
            {
                Sprite sprite = theme.ButtonSprite;
                Image.Type type = sprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;

                if (image.sprite != sprite || image.type != type)
                {
                    if (recordUndo)
                    {
                        Undo.RecordObject(image, "Apply UI Theme");
                    }

                    image.sprite = sprite;
                    image.type = type;
                    image.preserveAspect = false;
                    MarkModified(image, recordUndo);
                    changed = true;
                }
            }

            return changed;
        }

        private static void MarkModified(Object target, bool inScene)
        {
            if (inScene)
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);
            }

            EditorUtility.SetDirty(target);
        }
    }
}
