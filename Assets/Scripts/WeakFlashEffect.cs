using System;
using UnityEngine;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Настройки «слабой вспышки» из ТЗ (спавн врага, исчезновение врага, батарея).
    /// Сериализуемая структура — встраивается в инспектор любого компонента.
    /// </summary>
    [Serializable]
    public struct WeakFlashSettings
    {
        [Tooltip("Необязательно: свой префаб эффекта (частицы и т.п.). Если задан — используется он.")]
        public GameObject prefabOverride;
        public Color color;
        [Min(0f)] public float lightIntensity;
        [Min(0.1f)] public float lightRange;
        [Min(0.05f)] public float duration;
        [Tooltip("Максимальный радиус светящейся сферы, м.")]
        [Min(0f)] public float glowRadius;
        [Tooltip("URP/Unlit Transparent материал для сферы. Если пусто — создаётся автоматически.")]
        public Material glowMaterial;

        public static WeakFlashSettings Default => new WeakFlashSettings
        {
            prefabOverride = null,
            color = new Color(0.85f, 0.95f, 1f, 1f),
            lightIntensity = 3f,
            lightRange = 2.5f,
            duration = 0.35f,
            glowRadius = 0.6f,
            glowMaterial = null
        };

        public void Spawn(Vector3 position, Transform parent = null)
        {
            if (prefabOverride != null)
            {
                GameObject instance = UnityEngine.Object.Instantiate(prefabOverride, position, Quaternion.identity, parent);
                UnityEngine.Object.Destroy(instance, Mathf.Max(duration, 2f));
                return;
            }

            WeakFlashEffect.Create(position, parent, this);
        }
    }

    /// <summary>
    /// Процедурная слабая вспышка: точечный свет + расширяющаяся полупрозрачная сфера, быстро гаснущие.
    /// Не требует ассетов (greybox).
    /// </summary>
    public sealed class WeakFlashEffect : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static Material sharedFallbackMaterial;

        private Light flashLight;
        private Transform glow;
        private MeshRenderer glowRenderer;
        private MaterialPropertyBlock propertyBlock;
        private WeakFlashSettings settings;
        private float elapsed;

        public static WeakFlashEffect Create(Vector3 position, Transform parent, WeakFlashSettings flashSettings)
        {
            var go = new GameObject("WeakFlash");
            go.transform.SetParent(parent, false);
            go.transform.position = position;

            var effect = go.AddComponent<WeakFlashEffect>();
            effect.Setup(flashSettings);
            return effect;
        }

        private void Setup(WeakFlashSettings flashSettings)
        {
            settings = flashSettings;
            settings.duration = Mathf.Max(0.05f, settings.duration);
            settings.lightRange = Mathf.Max(0.1f, settings.lightRange);
            propertyBlock = new MaterialPropertyBlock();

            flashLight = gameObject.AddComponent<Light>();
            flashLight.type = LightType.Point;
            flashLight.color = settings.color;
            flashLight.range = settings.lightRange;
            flashLight.intensity = settings.lightIntensity;
            flashLight.shadows = LightShadows.None;

            if (settings.glowRadius > 0f)
            {
                GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                sphere.name = "Glow";
                Destroy(sphere.GetComponent<Collider>());
                sphere.transform.SetParent(transform, false);
                sphere.transform.localScale = Vector3.zero;

                glow = sphere.transform;
                glowRenderer = sphere.GetComponent<MeshRenderer>();
                glowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                glowRenderer.receiveShadows = false;

                Material material = settings.glowMaterial != null ? settings.glowMaterial : GetFallbackMaterial();
                if (material != null)
                {
                    glowRenderer.sharedMaterial = material;
                }
            }

            ApplyProgress(0f);
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / settings.duration);
            ApplyProgress(t);

            if (t >= 1f)
            {
                Destroy(gameObject);
            }
        }

        private void ApplyProgress(float t)
        {
            float fade = (1f - t) * (1f - t);

            if (flashLight != null)
            {
                flashLight.intensity = settings.lightIntensity * fade;
            }

            if (glow != null)
            {
                float diameter = settings.glowRadius * 2f * Mathf.Lerp(0.3f, 1f, 1f - (1f - t) * (1f - t));
                glow.localScale = Vector3.one * diameter;

                Color c = settings.color;
                c.a = 0.6f * fade;
                glowRenderer.GetPropertyBlock(propertyBlock);
                propertyBlock.SetColor(BaseColorId, c);
                propertyBlock.SetColor(ColorId, c);
                glowRenderer.SetPropertyBlock(propertyBlock);
            }
        }

        private static Material GetFallbackMaterial()
        {
            if (sharedFallbackMaterial != null)
            {
                return sharedFallbackMaterial;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
            {
                return null;
            }

            sharedFallbackMaterial = new Material(shader) { name = "WeakFlash_Fallback" };
            sharedFallbackMaterial.SetFloat("_Surface", 1f);
            sharedFallbackMaterial.SetFloat("_Blend", 2f); // Additive
            sharedFallbackMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            sharedFallbackMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            sharedFallbackMaterial.SetFloat("_ZWrite", 0f);
            sharedFallbackMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            sharedFallbackMaterial.SetOverrideTag("RenderType", "Transparent");
            sharedFallbackMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return sharedFallbackMaterial;
        }
    }
}
