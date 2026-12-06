using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

public static class Pr6Layers
{
    public const uint Obstacle = 1u << 4;
    public const uint SlowSurface = 1u << 5;
    public const uint NavQuery = 1u << 6;
}

public struct Practice6Config : IComponentData { }

public struct Pr6TargetTag : IComponentData { }

public struct Pr6ObstacleTag : IComponentData { }

public struct Pr6UnitTag : IComponentData { }

public struct FlowFieldGridData : IComponentData
{
    public float2 Origin;
    public int Width;
    public int Height;
    public float CellSize;
    public int2 LastTargetCell;
    public bool IsTopologyBuilt;
    public bool IsFieldBuilt;
    public int BuildCount;
}

[InternalBufferCapacity(0)]
public struct FlowFieldCell : IBufferElementData
{
    public bool Walkable;
    public byte AllowedNeighborsMask;
    public byte CostMultiplier;
    public int BestCost;
    public float2 Direction;
}

public struct Practice6Commands : IComponentData
{
    public int SpawnRequests;
    public bool CycleTargetPosition;
    public int TargetPresetIndex;
    public Entity UnitPrefab;
    public Random Random;
    public int TotalAttackHits;
}

public struct Pr6MovementData : IComponentData
{
    public float Speed;
    public float StoppingDistance;
}

public struct Pr6StaminaData : IComponentData
{
    public float Current;
    public float Max;
    public float DrainRate;
    public float RecoveryRate;
}

public struct Pr6AttackData : IComponentData
{
    public float AttackInterval;
    public float Timer;
    public int HitsDone;
}

public interface IStateTag { }

public struct UnitMoveToTargetState : IComponentData, IEnableableComponent, IStateTag { }

public struct UnitRestState : IComponentData, IEnableableComponent, IStateTag { }

public struct UnitAttackState : IComponentData, IEnableableComponent, IStateTag { }

[BurstCompile]
public static class StateMachineUtility
{
    [BurstCompile]
    public static void SwitchState<TFrom, TTo>(EnabledRefRW<TFrom> fromTag, EnabledRefRW<TTo> toTag)
        where TFrom : unmanaged, IComponentData, IEnableableComponent, IStateTag
        where TTo : unmanaged, IComponentData, IEnableableComponent, IStateTag
    {
        fromTag.ValueRW = false;
        toTag.ValueRW = true;
    }
}
