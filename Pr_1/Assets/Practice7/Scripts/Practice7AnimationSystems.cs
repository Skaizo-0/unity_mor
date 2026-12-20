using Latios.Kinemation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

// система синхронизирует enableable состояния из 6 практики с нужным клипом анимации через плавный переход
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(UnitAttackStateSystem))]
public partial struct StateToAnimationSystem : ISystem
{
    public void OnCreate(ref SystemState state)
    {
        // работаем только когда на сцене есть анимированные сущности с клипами и переходами
        state.RequireForUpdate<UnitAnimationClipsHolder>();
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        // запускаем параллельную джобу проверки активного enableable тега состояния каждого агента
        var job = new StateToAnimationJob
        {
            MoveStateLookup = SystemAPI.GetComponentLookup<UnitMoveToTargetState>(true),
            RestStateLookup = SystemAPI.GetComponentLookup<UnitRestState>(true),
            AttackStateLookup = SystemAPI.GetComponentLookup<UnitAttackState>(true),
            BlendDuration = 0.25f
        };

        state.Dependency = job.ScheduleParallel(state.Dependency);
    }
}

// параллельная джоба сопоставляет активное состояние стейт машины с индексом клипа 0 бег 1 отдых 2 действие у цели
[BurstCompile]
[WithAll(typeof(Pr6UnitTag))]
public partial struct StateToAnimationJob : IJobEntity
{
    // таблицы тегов состояний открыты только для чтения поэтому безопасны при параллельном переборе
    [ReadOnly] public ComponentLookup<UnitMoveToTargetState> MoveStateLookup;
    [ReadOnly] public ComponentLookup<UnitRestState> RestStateLookup;
    [ReadOnly] public ComponentLookup<UnitAttackState> AttackStateLookup;
    public float BlendDuration;

    void Execute(
        Entity entity,
        in UnitAnimationClipsHolder clipsHolder,
        in UnitAnimationState animationState,
        ref UnitAnimationTransition animationTransition)
    {
        if (!clipsHolder.AnimationsReference.IsCreated) return;
        int clipCount = clipsHolder.AnimationsReference.Value.clips.Length;
        if (clipCount == 0) return;

        // выбираем целевой индекс клипа в зависимости от того какой enableable тег сейчас включен
        int desiredClip = 0;
        if (MoveStateLookup.HasComponent(entity) && MoveStateLookup.IsComponentEnabled(entity))
        {
            desiredClip = 0;
        }
        else if (RestStateLookup.HasComponent(entity) && RestStateLookup.IsComponentEnabled(entity))
        {
            desiredClip = math.min(1, clipCount - 1);
        }
        else if (AttackStateLookup.HasComponent(entity) && AttackStateLookup.IsComponentEnabled(entity))
        {
            desiredClip = math.min(2, clipCount - 1);
        }

        // запускаем плавный инерционный переход к нужному клипу сама утилита игнорирует повторный вызов для того же клипа
        var info = new TransitionInfo
        {
            TargetClipID = desiredClip,
            TargetTime = 0f,
            Duration = BlendDuration
        };
        AnimationUtilities.StartAnimationTransition(in info, in animationState, ref animationTransition);
    }
}

// система воспроизведения анимаций в burst обновляет скелеты optimized skeleton и выполняет плавные переходы inertial blend
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(StateToAnimationSystem))]
public partial struct AnimationPlayerSystem : ISystem
{
    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<UnitAnimationClipsHolder>();
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        // передаем шаг времени в параллельную джобу проигрывания поз скелетов
        var job = new AnimationPlayerJob
        {
            DeltaTime = math.max(SystemAPI.Time.DeltaTime, 0.0001f)
        };

        state.Dependency = job.ScheduleParallel(state.Dependency);
    }
}

// параллельная burst джоба записывает позы костей в optimizedskeletonaspect и сглаживает переходы между клипами по шпаргалке
[BurstCompile]
public partial struct AnimationPlayerJob : IJobEntity
{
    public float DeltaTime;

    public void Execute(
        in UnitAnimationClipsHolder animationClips,
        ref UnitAnimationState animationState,
        ref UnitAnimationTransition transition,
        in LocalToWorld localToWorld,
        RefRO<OptimizedSkeletonHierarchyBlobReference> hierarchy,
        RefRW<OptimizedSkeletonState> skeletonState,
        DynamicBuffer<OptimizedBoneTransform> boneTransforms,
        DynamicBuffer<OptimizedBoneInertialBlendState> inertialBlendStates,
        DynamicBuffer<DependentSkinnedMesh> dependentSkinnedMeshes)
    {
        if (!animationClips.AnimationsReference.IsCreated) return;

        // собираем аспект оптимизированного скелета latios для работы со всеми костями одной сущности сразу
        var skeleton = new OptimizedSkeletonAspect(
            in localToWorld,
            hierarchy,
            skeletonState,
            ref boneTransforms,
            ref inertialBlendStates,
            dependentSkinnedMeshes);

        ref var clipSet = ref animationClips.AnimationsReference.Value;
        int clipCount = clipSet.clips.Length;
        if (clipCount == 0) return;

        int safeCurrentId = math.clamp(animationState.CurrentClipID, 0, clipCount - 1);

        // обычное проигрывание текущего клипа когда плавный переход не активен
        if (transition.Active == 0)
        {
            ref var clip = ref clipSet.clips[safeCurrentId];
            animationState.Time += DeltaTime * animationState.Speed;
            float clipTime = clip.LoopToClipTime(animationState.Time);

            // записываем позу костей текущего клипа в скелет и синхронизируем трансформации костей
            clip.SamplePose(ref skeleton, clipTime, 1f);
            skeleton.EndSamplingAndSync();
            return;
        }

        // сэмплируем позу целевого клипа на его текущем тайминге чтобы передать ее в буфер текущей позы скелета
        int safeTargetId = math.clamp(transition.TargetClipID, 0, clipCount - 1);
        transition.TargetTime += DeltaTime * animationState.Speed;
        ref var targetClip = ref clipSet.clips[safeTargetId];
        float targetClipTime = targetClip.LoopToClipTime(transition.TargetTime);
        targetClip.SamplePose(ref skeleton, targetClipTime, 1f);

        // выполняется ровно один раз в самом начале перехода чтобы зафиксировать разницу и скорость между прошлыми кадрами и целевой позой
        if (transition.NeedsStart == 1)
        {
            skeleton.StartNewInertialBlend(DeltaTime, math.max(transition.Duration, 0.01f));
            transition.NeedsStart = 0;
        }

        // применяем инерционное сглаживание перехода между старой и новой анимацией и завершаем синхронизацию скелета
        transition.Elapsed += DeltaTime;
        skeleton.InertialBlend(transition.Elapsed);
        skeleton.EndSamplingAndSync();

        // когда время перехода истекло фиксируем новый клип как текущий и выключаем режим перехода
        if (transition.Elapsed >= transition.Duration)
        {
            animationState.CurrentClipID = safeTargetId;
            animationState.Time = transition.TargetTime;
            transition.Active = 0;
            transition.NeedsStart = 0;
        }
    }
}
