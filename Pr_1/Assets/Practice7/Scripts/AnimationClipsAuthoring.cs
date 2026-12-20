using System.Collections.Generic;
using Latios.Authoring;
using Latios.Kinemation;
using Latios.Kinemation.Authoring;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

// единый authoring компонент на 3d модели запекает клипы через smartblobber а также состояние и переход анимации
public class AnimationClipsAuthoring : MonoBehaviour
{
    // список клипов 0 бег 1 отдых 2 действие у цели
    public List<AnimationClip> clips = new List<AnimationClip>();
    // скорость воспроизведения анимации
    public float animationSpeed = 1f;
}

// временная структура smartbake передает список клипов в smartblobber и сохраняет готовый blob на сущность
[TemporaryBakingType]
public struct AnimationClipsSmartBakeItem : ISmartBakeItem<AnimationClipsAuthoring>
{
    // дескриптор асинхронного запроса создания blob с набором клипов скелета
    SmartBlobberHandle<SkeletonClipSetBlob> blob;

    public bool Bake(AnimationClipsAuthoring authoring, IBaker baker)
    {
        // проверяем что список клипов не пустой и на объекте есть animator со скелетом
        if (authoring.clips == null || authoring.clips.Count == 0) return false;
        Animator animator = baker.GetComponent<Animator>();
        if (animator == null) return false;

        Entity entity = baker.GetEntity(TransformUsageFlags.Dynamic);

        // формируем временный массив конфигураций каждого клипа для smartblobber
        var configs = new NativeArray<SkeletonClipConfig>(authoring.clips.Count, Allocator.Temp);
        for (int i = 0; i < authoring.clips.Count; i++)
        {
            AnimationClip clipAsset = authoring.clips[i];
            configs[i] = new SkeletonClipConfig
            {
                clip = clipAsset,
                settings = SkeletonClipCompressionSettings.kDefaultSettings,
                events = clipAsset != null ? clipAsset.ExtractKinemationClipEvents(Allocator.Temp) : default
            };
        }

        // отправляем запрос в smartblobber который сам запечет позы костей из animator и клипов в blob
        blob = baker.RequestCreateBlobAsset(animator, configs);

        // сразу добавляем на сущность компоненты держателя клипов текущего состояния и перехода
        baker.AddComponent<UnitAnimationClipsHolder>(entity);
        baker.AddComponent(entity, new UnitAnimationState
        {
            CurrentClipID = 0,
            Time = 0f,
            Speed = math.max(0.1f, authoring.animationSpeed)
        });
        baker.AddComponent(entity, new UnitAnimationTransition
        {
            Active = 0,
            NeedsStart = 0
        });
        return true;
    }

    // вызывается после завершения работы smartblobber чтобы записать готовую ссылку на blob в компонент сущности
    public void PostProcessBlobRequests(EntityManager entityManager, Entity entity)
    {
        entityManager.SetComponentData(entity, new UnitAnimationClipsHolder
        {
            AnimationsReference = blob.Resolve(entityManager)
        });
    }
}

// связка smartbaker запускает animationclipssmartbakeitem для каждого animationclipsauthoring на сцене
public class AnimationClipsBaker : SmartBaker<AnimationClipsAuthoring, AnimationClipsSmartBakeItem>
{
}
