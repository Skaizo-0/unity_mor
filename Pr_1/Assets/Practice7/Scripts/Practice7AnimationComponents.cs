using Latios.Kinemation;
using Unity.Burst;
using Unity.Entities;

// компонент хранит ссылку на запеченный blob с массивом всех анимационных клипов скелета
public struct UnitAnimationClipsHolder : IComponentData
{
    public BlobAssetReference<SkeletonClipSetBlob> AnimationsReference;
}

// компонент хранит текущее состояние проигрывания активного клипа
public struct UnitAnimationState : IComponentData
{
    // индекс текущего проигрываемого клипа 0 бег 1 отдых 2 действие у цели
    public int CurrentClipID;
    // текущее накопленное время проигрывания клипа в секундах
    public float Time;
    // множитель скорости воспроизведения анимации
    public float Speed;
}

// компонент хранит состояние плавного инерционного перехода между старым и новым клипом
public struct UnitAnimationTransition : IComponentData
{
    // индекс клипа в который выполняется плавный переход
    public int TargetClipID;
    // текущее время проигрывания целевого клипа во время перехода
    public float TargetTime;
    // общая длительность плавного инерционного смешивания в секундах
    public float Duration;
    // сколько времени уже прошло с момента запуска перехода
    public float Elapsed;
    // флаг 1 означает что переход сейчас идет а 0 что играет обычный клип
    public byte Active;
    // флаг 1 срабатывает ровно один раз в начале перехода чтобы вызвать startnewinertialblend
    public byte NeedsStart;
}

// вспомогательная структура параметров для запуска перехода между анимациями
public struct TransitionInfo
{
    public int TargetClipID;
    public float TargetTime;
    public float Duration;
}

// статическая burst утилита запуска плавного перехода между клипами по образцу из шпаргалки
[BurstCompile]
public static class AnimationUtilities
{
    // безопасно запускает переход если нужный клип еще не играет и переход к нему еще не запущен
    [BurstCompile]
    public static void StartAnimationTransition(
        in TransitionInfo transitionInfo,
        in UnitAnimationState currentState,
        ref UnitAnimationTransition transition)
    {
        // если перехода нет и запрошен тот же клип который уже играет ничего не перезапускаем
        if (transition.Active == 0 && transitionInfo.TargetClipID == currentState.CurrentClipID)
        {
            return;
        }

        // если переход к этому же клипу уже идет не сбрасываем его заново каждый кадр
        if (transition.Active == 1 && transitionInfo.TargetClipID == transition.TargetClipID)
        {
            return;
        }

        // активируем флаги перехода и записываем целевой клип и длительность бленда
        transition.Active = 1;
        transition.NeedsStart = 1;
        transition.Elapsed = 0f;
        transition.Duration = transitionInfo.Duration;
        transition.TargetClipID = transitionInfo.TargetClipID;
        transition.TargetTime = transitionInfo.TargetTime;
    }
}
