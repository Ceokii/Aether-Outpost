using System.Collections;
using AetherOutpost.Core;
using UnityEngine;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Визуальное поле Девайса (Module 3.1 / 3.4): полупрозрачная полусфера и светящийся круг на полу
    /// с общим масштабом XZ и постоянной высотой купола. Меши строятся процедурно, поэтому не нужны внешние модели.
    /// • SetColor — зелёный / жёлтый / красный (состояния здоровья Девайса).
    /// • PrepareHidden + Grow — появление «растяжением из центра» после сборки Девайса.
    /// • Постоянное слабое переливание (пульсация прозрачности/яркости).
    /// • «Кольца» по куполу, плавно стекающие сверху вниз: процедурная текстура 4×256 (создаётся один раз)
    ///   + сдвиг UV через MaterialPropertyBlock — без своих шейдеров, дёшево для телефона.
    /// • SetFlicker — мерцание при повреждении (жёлтый — слабое, красный — сильное).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DeviceFieldVisual : MonoBehaviour
    {
        private const float FieldRadius = FieldGeometry.BaseRadius;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private const int RingTextureHeight = 256;

        [Header("Materials (URP)")]
        [Tooltip("URP/Lit или URP/Unlit, Surface Type = Transparent, Render Face = Both.")]
        [SerializeField] private Material hemisphereMaterial;
        [Tooltip("URP/Unlit (или Lit с Emission), Surface Type = Transparent.")]
        [SerializeField] private Material floorRingMaterial;

        [Header("Hemisphere")]
        [SerializeField, Range(0f, 1f)] private float hemisphereAlpha = 0.18f;
        [SerializeField, Range(8, 128)] private int hemisphereLongitudeSegments = 64;
        [SerializeField, Range(4, 64)] private int hemisphereLatitudeSegments = 20;

        [Header("Floor Ring")]
        [SerializeField, Range(0f, 1f)] private float floorRingAlpha = 0.9f;
        [Tooltip("Ширина кольца при базовом радиусе, масштабируется вместе с полем.")]
        [SerializeField, Range(0.01f, 0.5f)] private float floorRingWidth = 0.06f;
        [Tooltip("Подъём над полом, чтобы избежать z-fighting с плоскостью AR.")]
        [SerializeField, Range(0f, 0.05f)] private float floorRingHeightOffset = 0.005f;
        [SerializeField, Range(16, 256)] private int floorRingSegments = 128;
        [SerializeField, Min(0f)] private float emissionIntensity = 2f;

        [Header("Initial Color")]
        [SerializeField] private Color initialColor = Color.green;

        [Header("Shimmer (переливание)")]
        [Tooltip("Амплитуда пульсации прозрачности (доля от базовой).")]
        [SerializeField, Range(0f, 0.8f)] private float shimmerAlphaAmplitude = 0.3f;
        [Tooltip("Амплитуда пульсации яркости.")]
        [SerializeField, Range(0f, 0.5f)] private float shimmerBrightnessAmplitude = 0.15f;
        [Tooltip("Скорость переливания (циклов в секунду).")]
        [SerializeField, Range(0.05f, 3f)] private float shimmerSpeed = 0.6f;
        [Tooltip("Прокрутка UV текстуры кольца на полу (по окружности). Купол использует кольца ниже.")]
        [SerializeField] private Vector2 uvScrollSpeed = new Vector2(0.03f, 0f);

        [Header("Кольца на куполе (переливание сверху вниз)")]
        [Tooltip("Включено — купол рисуется процедурными кольцами (текстура Base Map материала игнорируется). " +
                 "Выключено — используется текстура материала (у неё должен быть Wrap Mode = Repeat).")]
        [SerializeField] private bool useProceduralRings = true;
        [Tooltip("Сколько колец одновременно на куполе (от пола до вершины).")]
        [SerializeField, Range(1, 20)] private int ringCount = 6;
        [Tooltip("Скорость стекания: сколько колец проходит через точку купола за секунду.")]
        [SerializeField, Range(0f, 3f)] private float ringSpeed = 0.35f;
        [Tooltip("Резкость колец: больше — тоньше и чётче.")]
        [SerializeField, Range(1f, 32f)] private float ringSharpness = 6f;
        [Tooltip("Прозрачность купола между кольцами (доля от Hemisphere Alpha).")]
        [SerializeField, Range(0f, 1f)] private float ringBaseAlpha = 0.45f;
        [Tooltip("Прозрачность на гребне кольца (доля от Hemisphere Alpha).")]
        [SerializeField, Range(0f, 1f)] private float ringPeakAlpha = 1f;

        [Header("Damage Flicker")]
        [Tooltip("Частота мерцания при повреждении (Гц шума).")]
        [SerializeField, Range(1f, 40f)] private float flickerFrequency = 14f;

        private MeshRenderer hemisphereRenderer;
        private MeshRenderer floorRingRenderer;
        private MaterialPropertyBlock propertyBlock;
        private Color currentColor;
        private bool isBuilt;
        private float flickerStrength;
        private float animationTime;
        private float noiseSeed;
        private Vector4 hemisphereBaseMapSt = new Vector4(1f, 1f, 0f, 0f);
        private Vector4 ringBaseMapSt = new Vector4(1f, 1f, 0f, 0f);
        private Coroutine growRoutine;
        private Vector3 fullScale = Vector3.one;
        private Texture2D ringTexture;

        public Color CurrentColor => currentColor;
        public bool IsVisible => gameObject.activeSelf;
        public float FlickerStrength => flickerStrength;
        public bool IsGrowing => growRoutine != null;

        private void Awake()
        {
            noiseSeed = Random.Range(0f, 100f);
            Build();
            SetColor(initialColor);
        }

        private void OnDestroy()
        {
            if (ringTexture != null)
            {
                Destroy(ringTexture);
                ringTexture = null;
            }
        }

        private void OnValidate()
        {
            // Правки колец в инспекторе во время игры применяются сразу.
            if (Application.isPlaying && ringTexture != null)
            {
                FillRingTexture(ringTexture);
            }
        }

        private void Update()
        {
            animationTime += Time.deltaTime;
            ApplyAnimatedColors();
        }

        /// <summary>
        /// Строит меши полусферы и кольца. Безопасно вызывать повторно.
        /// </summary>
        public void Build()
        {
            if (isBuilt)
            {
                return;
            }

            propertyBlock = new MaterialPropertyBlock();

            if (hemisphereMaterial == null)
            {
                hemisphereMaterial = CreateFallbackTransparentMaterial("DeviceField_Hemisphere_Fallback", true);
            }

            if (floorRingMaterial == null)
            {
                floorRingMaterial = CreateFallbackTransparentMaterial("DeviceField_Ring_Fallback", false);
            }

            hemisphereBaseMapSt = ReadBaseMapSt(hemisphereMaterial);
            ringBaseMapSt = ReadBaseMapSt(floorRingMaterial);

            if (useProceduralRings)
            {
                ringTexture = new Texture2D(4, RingTextureHeight, TextureFormat.RGBA32, false)
                {
                    name = "DeviceField_Rings",
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Bilinear
                };
                FillRingTexture(ringTexture);
            }

            hemisphereRenderer = CreateChildRenderer("Hemisphere",
                BuildHemisphereMesh(FieldRadius, hemisphereLongitudeSegments, hemisphereLatitudeSegments),
                hemisphereMaterial);

            floorRingRenderer = CreateChildRenderer("FloorRing",
                BuildRingMesh(FieldRadius - floorRingWidth, FieldRadius, floorRingSegments),
                floorRingMaterial);
            floorRingRenderer.transform.localPosition = new Vector3(0f, floorRingHeightOffset, 0f);

            isBuilt = true;
        }

        /// <summary>
        /// Задаёт базовый цвет поля. Альфа берётся из настроек полусферы и кольца,
        /// переливание и мерцание накладываются поверх каждый кадр.
        /// </summary>
        public void SetColor(Color color)
        {
            Build();
            currentColor = color;
            ApplyAnimatedColors();
        }

        /// <summary>
        /// Сила мерцания 0..1: 0 — нет, ~0.3 — слабое (жёлтый), ~0.8 — сильное (красный).
        /// </summary>
        public void SetFlicker(float strength)
        {
            flickerStrength = Mathf.Clamp01(strength);
        }

        public void SetVisible(bool visible)
        {
            gameObject.SetActive(visible);
        }

        /// <summary>
        /// Поле существует, но невидимо (масштаб 0) — ждёт окончания сборки Девайса.
        /// </summary>
        public void PrepareHidden(FieldGeometry field)
        {
            fullScale = field.HorizontalScale;
            Build();
            StopGrow();
            gameObject.SetActive(true);
            transform.localScale = Vector3.zero;
        }

        /// <summary>
        /// Рост от центра до заданного радиуса за duration секунд (ease-out).
        /// Не блокирует вызывающий код — реплики идут параллельно.
        /// </summary>
        public void Grow(float duration)
        {
            Build();
            StopGrow();
            gameObject.SetActive(true);
            growRoutine = StartCoroutine(GrowRoutine(Mathf.Max(0.01f, duration)));
        }

        private IEnumerator GrowRoutine(float duration)
        {
            float elapsed = 0f;
            transform.localScale = Vector3.zero;

            while (elapsed < duration)
            {
                yield return null;
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);

                // Ease-out cubic: быстрый выброс из центра и мягкое «доталкивание» до края поля.
                float eased = 1f - Mathf.Pow(1f - t, 3f);
                transform.localScale = fullScale * eased;
            }

            transform.localScale = fullScale;
            growRoutine = null;
        }

        private void StopGrow()
        {
            if (growRoutine != null)
            {
                StopCoroutine(growRoutine);
                growRoutine = null;
            }
        }

        private void ApplyAnimatedColors()
        {
            if (!isBuilt)
            {
                return;
            }

            float phase = animationTime * shimmerSpeed * Mathf.PI * 2f;

            // Переливание: две несинхронные синусоиды — пульсация не выглядит механической.
            float shimmer = 1f + shimmerAlphaAmplitude * (0.6f * Mathf.Sin(phase) + 0.4f * Mathf.Sin(phase * 2.3f + 1.7f));
            float brightness = 1f + shimmerBrightnessAmplitude * Mathf.Sin(phase * 0.65f + 0.4f);
            float flicker = EvaluateFlicker();

            float hemiAlpha = Mathf.Clamp01(hemisphereAlpha * shimmer * flicker);
            float ringAlpha = Mathf.Clamp01(floorRingAlpha * Mathf.Lerp(1f, shimmer, 0.5f) * flicker);

            Color tinted = new Color(
                Mathf.Clamp01(currentColor.r * brightness),
                Mathf.Clamp01(currentColor.g * brightness),
                Mathf.Clamp01(currentColor.b * brightness),
                1f);

            // Смещения UV всегда в пределах 0..1 (Repeat): иначе при Wrap Mode = Clamp текстура со временем
            // «уезжала» — растягивалась по окружности и пропадала сверху вниз.
            float floorScroll = Mathf.Repeat(uvScrollSpeed.x * animationTime, 1f);

            Vector4 hemisphereSt;
            if (ringTexture != null)
            {
                // Тайлинг по V = число колец; рост смещения сдвигает узор к низу купола (к полу).
                float ringOffset = Mathf.Repeat(animationTime * ringSpeed, 1f);
                hemisphereSt = new Vector4(1f, ringCount, 0f, ringOffset);
            }
            else
            {
                Vector2 scroll = uvScrollSpeed * animationTime;
                hemisphereSt = new Vector4(hemisphereBaseMapSt.x, hemisphereBaseMapSt.y,
                    Mathf.Repeat(hemisphereBaseMapSt.z + scroll.x, 1f), Mathf.Repeat(hemisphereBaseMapSt.w + scroll.y, 1f));
            }

            ApplyColor(hemisphereRenderer, new Color(tinted.r, tinted.g, tinted.b, hemiAlpha), 0f, hemisphereSt, ringTexture);
            ApplyColor(floorRingRenderer, new Color(tinted.r, tinted.g, tinted.b, ringAlpha), emissionIntensity * brightness * flicker,
                new Vector4(ringBaseMapSt.x, ringBaseMapSt.y, Mathf.Repeat(ringBaseMapSt.z + floorScroll, 1f), ringBaseMapSt.w), null);
        }

        /// <summary>
        /// Один период кольца по V: прозрачность от ringBaseAlpha (между кольцами) до ringPeakAlpha (гребень).
        /// Цвет белый — оттенок задаёт цвет поля (зелёный/жёлтый/красный).
        /// </summary>
        private void FillRingTexture(Texture2D texture)
        {
            var pixels = new Color32[texture.width * texture.height];
            for (int y = 0; y < texture.height; y++)
            {
                float v = (y + 0.5f) / texture.height;
                float wave = 0.5f + 0.5f * Mathf.Cos((v - 0.5f) * Mathf.PI * 2f); // гребень в центре периода
                float alpha = Mathf.Lerp(ringBaseAlpha, ringPeakAlpha, Mathf.Pow(wave, ringSharpness));
                var color = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));

                for (int x = 0; x < texture.width; x++)
                {
                    pixels[y * texture.width + x] = color;
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        /// <summary>
        /// Множитель 0..1 для мерцания. Слабое: мелкая рябь яркости. Сильное: рябь + резкие провалы почти до нуля.
        /// </summary>
        private float EvaluateFlicker()
        {
            if (flickerStrength <= 0f)
            {
                return 1f;
            }

            float fast = Mathf.PerlinNoise(animationTime * flickerFrequency, noiseSeed);
            float result = Mathf.Lerp(1f, 0.35f + 0.65f * fast, flickerStrength);

            // Сильное мерцание: короткие «сбои» поля.
            if (flickerStrength > 0.5f)
            {
                float glitch = Mathf.PerlinNoise(animationTime * flickerFrequency * 0.37f, noiseSeed + 17f);
                if (glitch > 0.68f)
                {
                    result *= Mathf.Lerp(1f, 0.1f, (flickerStrength - 0.5f) * 2f);
                }
            }

            return result;
        }

        private void ApplyColor(MeshRenderer targetRenderer, Color color, float emission, Vector4 baseMapSt, Texture overrideTexture)
        {
            if (targetRenderer == null)
            {
                return;
            }

            targetRenderer.GetPropertyBlock(propertyBlock);
            propertyBlock.SetColor(BaseColorId, color);
            propertyBlock.SetColor(ColorId, color);
            propertyBlock.SetColor(EmissionColorId, new Color(color.r, color.g, color.b, 1f) * emission);
            propertyBlock.SetVector(BaseMapStId, baseMapSt);
            if (overrideTexture != null)
            {
                propertyBlock.SetTexture(BaseMapId, overrideTexture);
                propertyBlock.SetTexture(MainTexId, overrideTexture);
            }

            targetRenderer.SetPropertyBlock(propertyBlock);
        }

        private static Vector4 ReadBaseMapSt(Material material)
        {
            if (material != null && material.HasProperty(BaseMapStId))
            {
                return material.GetVector(BaseMapStId);
            }

            return new Vector4(1f, 1f, 0f, 0f);
        }

        /// <summary>
        /// Резервный прозрачный URP/Unlit материал, если материалы не назначены в инспекторе.
        /// </summary>
        private Material CreateFallbackTransparentMaterial(string materialName, bool doubleSided)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
            {
                Debug.LogWarning("[DeviceFieldVisual] Шейдер URP/Unlit не найден. Назначьте материалы поля вручную.", this);
                return null;
            }

            var material = new Material(shader) { name = materialName };
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_Cull", doubleSided ? 0f : 2f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return material;
        }

        private MeshRenderer CreateChildRenderer(string childName, Mesh mesh, Material material)
        {
            Transform existing = transform.Find(childName);
            GameObject child = existing != null ? existing.gameObject : new GameObject(childName);
            child.transform.SetParent(transform, false);
            child.transform.localPosition = Vector3.zero;
            child.transform.localRotation = Quaternion.identity;
            child.transform.localScale = Vector3.one;

            MeshFilter filter = child.GetComponent<MeshFilter>();
            if (filter == null)
            {
                filter = child.AddComponent<MeshFilter>();
            }

            filter.sharedMesh = mesh;

            MeshRenderer meshRenderer = child.GetComponent<MeshRenderer>();
            if (meshRenderer == null)
            {
                meshRenderer = child.AddComponent<MeshRenderer>();
            }

            meshRenderer.sharedMaterial = material;
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;

            return meshRenderer;
        }

        /// <summary>
        /// Верхняя полусфера радиуса radius с центром в (0,0,0), нормали наружу.
        /// </summary>
        private static Mesh BuildHemisphereMesh(float radius, int longitudeSegments, int latitudeSegments)
        {
            int columns = longitudeSegments + 1;
            int rows = latitudeSegments + 1;

            var vertices = new Vector3[columns * rows];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[longitudeSegments * latitudeSegments * 6];

            for (int lat = 0; lat < rows; lat++)
            {
                // theta: 0 = экватор (пол), PI/2 = вершина.
                float theta = (float)lat / latitudeSegments * Mathf.PI * 0.5f;
                float cosTheta = Mathf.Cos(theta);
                float sinTheta = Mathf.Sin(theta);

                for (int lon = 0; lon < columns; lon++)
                {
                    float phi = (float)lon / longitudeSegments * Mathf.PI * 2f;
                    var direction = new Vector3(cosTheta * Mathf.Cos(phi), sinTheta, cosTheta * Mathf.Sin(phi));

                    int index = lat * columns + lon;
                    vertices[index] = direction * radius;
                    normals[index] = direction;
                    uvs[index] = new Vector2((float)lon / longitudeSegments, (float)lat / latitudeSegments);
                }
            }

            int t = 0;
            for (int lat = 0; lat < latitudeSegments; lat++)
            {
                for (int lon = 0; lon < longitudeSegments; lon++)
                {
                    int a = lat * columns + lon;
                    int b = a + columns;

                    triangles[t++] = a;
                    triangles[t++] = b;
                    triangles[t++] = a + 1;

                    triangles[t++] = a + 1;
                    triangles[t++] = b;
                    triangles[t++] = b + 1;
                }
            }

            var mesh = new Mesh { name = "DeviceField_Hemisphere" };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Плоское кольцо в плоскости XZ, лицевая сторона смотрит вверх (+Y).
        /// </summary>
        private static Mesh BuildRingMesh(float innerRadius, float outerRadius, int segments)
        {
            var vertices = new Vector3[(segments + 1) * 2];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[segments * 6];

            for (int i = 0; i <= segments; i++)
            {
                float phi = (float)i / segments * Mathf.PI * 2f;
                float cos = Mathf.Cos(phi);
                float sin = Mathf.Sin(phi);
                float u = (float)i / segments;

                int inner = i * 2;
                int outer = inner + 1;

                vertices[inner] = new Vector3(cos * innerRadius, 0f, sin * innerRadius);
                vertices[outer] = new Vector3(cos * outerRadius, 0f, sin * outerRadius);
                normals[inner] = Vector3.up;
                normals[outer] = Vector3.up;
                uvs[inner] = new Vector2(u, 0f);
                uvs[outer] = new Vector2(u, 1f);
            }

            int t = 0;
            for (int i = 0; i < segments; i++)
            {
                int inner = i * 2;
                int outer = inner + 1;
                int nextInner = inner + 2;
                int nextOuter = inner + 3;

                triangles[t++] = inner;
                triangles[t++] = nextOuter;
                triangles[t++] = outer;

                triangles[t++] = inner;
                triangles[t++] = nextInner;
                triangles[t++] = nextOuter;
            }

            var mesh = new Mesh { name = "DeviceField_FloorRing" };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
