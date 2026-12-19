using System;
using System.Collections;
using System.Collections.Generic;
using AetherOutpost.Gameplay;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AetherOutpost.Core
{
    /// <summary>
    /// «Прогрев» визуала префабов на экране загрузки, чтобы при ПЕРВОМ появлении врага/батарейки
    /// на телефоне не было подвисания.
    ///
    /// Подвисание при первом показе объекта почти всегда даёт GPU: компиляция вариантов шейдера (PSO),
    /// загрузка меша и текстур в видеопамять. Здесь каждый префаб один раз рисуется скрытой камерой
    /// в маленькую текстуру — с направленным светом с мягкими тенями (как в AR-сцене) и точечным светом
    /// (как у вспышки попадания). Скрипты префабов НЕ запускаются: рисуются только копии мешей
    /// с теми же материалами, поэтому никакой игровой логики, звука и спавна не происходит.
    /// Всё, что прогрето, остаётся в памяти до конца сессии (префабы держит GameAudio, DDOL).
    /// </summary>
    public static class PrefabWarmup
    {
        private const int WarmupLayer = 31;
        private const int TextureSize = 256;
        private static readonly Vector3 WarmupOrigin = new Vector3(0f, -10000f, 0f);

        /// <summary>
        /// Рисует каждый префаб из списка по одному кадру. progress — 0..1.
        /// </summary>
        public static IEnumerator WarmUp(IList<GameObject> prefabs, Action<float> progress)
        {
            var unique = new List<GameObject>();
            if (prefabs != null)
            {
                for (int i = 0; i < prefabs.Count; i++)
                {
                    if (prefabs[i] != null && !unique.Contains(prefabs[i]))
                    {
                        unique.Add(prefabs[i]);
                    }
                }
            }

            if (unique.Count == 0)
            {
                progress?.Invoke(1f);
                yield break;
            }

            float started = Time.realtimeSinceStartup;

            var root = new GameObject("[PrefabWarmup]") { hideFlags = HideFlags.DontSave };
            root.transform.position = WarmupOrigin;

            RenderTexture target = RenderTexture.GetTemporary(TextureSize, TextureSize, 24, RenderTextureFormat.ARGB32);

            Camera camera = CreateCamera(root.transform, target);
            Light sun = CreateLight(root.transform, "WarmupSun", LightType.Directional, LightShadows.Soft);
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            Light point = CreateLight(root.transform, "WarmupPoint", LightType.Point, LightShadows.None);
            point.range = 5f;
            point.intensity = 2f;

            try
            {
                for (int i = 0; i < unique.Count; i++)
                {
                    GameObject proxy = BuildProxy(unique[i], root.transform, out Bounds bounds, out int rendererCount);

                    if (rendererCount > 0)
                    {
                        FrameCamera(camera, bounds);
                        point.transform.position = bounds.center + Vector3.up * Mathf.Max(0.5f, bounds.extents.magnitude);
                        camera.Render();
                    }

                    progress?.Invoke((i + 1f) / unique.Count);

                    // Один кадр между префабами — экран загрузки продолжает обновляться.
                    yield return null;

                    Object.Destroy(proxy);
                }
            }
            finally
            {
                if (camera != null)
                {
                    camera.targetTexture = null;
                }

                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(root);
            }

            Debug.Log($"[PrefabWarmup] Прогрето префабов: {unique.Count} за {Time.realtimeSinceStartup - started:F2} с.");
        }

        private static Camera CreateCamera(Transform parent, RenderTexture target)
        {
            var go = new GameObject("WarmupCamera");
            go.transform.SetParent(parent, false);

            Camera camera = go.AddComponent<Camera>();
            camera.enabled = false; // рисуем только вручную через Render()
            camera.targetTexture = target;
            camera.cullingMask = 1 << WarmupLayer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 1000f;
            return camera;
        }

        private static Light CreateLight(Transform parent, string name, LightType type, LightShadows shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);

            Light light = go.AddComponent<Light>();
            light.type = type;
            light.shadows = shadows;
            light.intensity = 1f;
            light.cullingMask = 1 << WarmupLayer;
            return light;
        }

        private static void FrameCamera(Camera camera, Bounds bounds)
        {
            float radius = Mathf.Max(0.05f, bounds.extents.magnitude);
            float distance = radius / Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) + radius;
            Vector3 direction = new Vector3(0f, -0.3f, 1f).normalized;

            camera.transform.position = bounds.center - direction * distance;
            camera.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            camera.farClipPlane = distance + radius * 4f;
        }

        /// <summary>
        /// Копия визуала префаба: только MeshFilter + MeshRenderer с теми же мешами, материалами и
        /// взаимным расположением. Неактивные части (например, второе лицо Tough) тоже включаются.
        /// </summary>
        private static GameObject BuildProxy(GameObject prefab, Transform parent, out Bounds bounds, out int rendererCount)
        {
            var container = new GameObject($"Warmup_{prefab.name}");
            container.layer = WarmupLayer;
            container.transform.SetParent(parent, false);

            bounds = new Bounds(parent.position, Vector3.zero);
            rendererCount = 0;
            bool hasBounds = false;

            Matrix4x4 toRootSpace = prefab.transform.worldToLocalMatrix;
            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer source = renderers[i];
                Mesh mesh = null;

                if (source is MeshRenderer)
                {
                    MeshFilter filter = source.GetComponent<MeshFilter>();
                    mesh = filter != null ? filter.sharedMesh : null;
                }
                else if (source is SkinnedMeshRenderer skinned)
                {
                    mesh = skinned.sharedMesh;
                }

                if (mesh == null)
                {
                    continue;
                }

                Matrix4x4 local = toRootSpace * source.transform.localToWorldMatrix;
                MeshRenderer proxyRenderer = AddProxyPart(container.transform, mesh, source.sharedMaterials, local);
                Encapsulate(ref bounds, ref hasBounds, proxyRenderer.bounds);
                rendererCount++;
            }

            // Tough: «повреждённое» лицо — отдельный меш, которого нет среди рендереров префаба.
            ToughEnemy tough = prefab.GetComponent<ToughEnemy>();
            if (tough != null && tough.DamagedMeshForWarmup != null)
            {
                Material[] materials = tough.DamagedMaterialsForWarmup;
                if (materials != null && materials.Length > 0)
                {
                    Matrix4x4 local = tough.ExpressionTransformForWarmup != null
                        ? toRootSpace * tough.ExpressionTransformForWarmup.localToWorldMatrix
                        : Matrix4x4.identity;

                    MeshRenderer proxyRenderer = AddProxyPart(container.transform, tough.DamagedMeshForWarmup, materials, local);
                    Encapsulate(ref bounds, ref hasBounds, proxyRenderer.bounds);
                    rendererCount++;
                }
            }

            return container;
        }

        private static MeshRenderer AddProxyPart(Transform container, Mesh mesh, Material[] materials, Matrix4x4 local)
        {
            var part = new GameObject(mesh.name) { layer = WarmupLayer };
            part.transform.SetParent(container, false);
            part.transform.localPosition = local.GetPosition();
            part.transform.localRotation = local.rotation;
            part.transform.localScale = local.lossyScale;

            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer meshRenderer = part.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterials = materials;
            meshRenderer.shadowCastingMode = ShadowCastingMode.On;
            meshRenderer.receiveShadows = true;
            return meshRenderer;
        }

        private static void Encapsulate(ref Bounds bounds, ref bool hasBounds, Bounds add)
        {
            if (!hasBounds)
            {
                bounds = add;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(add);
            }
        }
    }
}
