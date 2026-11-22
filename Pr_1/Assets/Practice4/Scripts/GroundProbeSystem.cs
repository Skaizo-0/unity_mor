using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;

// лучи читают только заново построенный физический мир а не ссылки прошлого шага
[BurstCompile]
[UpdateInGroup(typeof(PhysicsSystemGroup))]
[UpdateAfter(typeof(PhysicsInitializeGroup))]
[UpdateBefore(typeof(PhysicsSimulationGroup))]
public partial struct GroundProbeSystem : ISystem
{
    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<Practice4Config>();
        state.RequireForUpdate<PhysicsWorldSingleton>();
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        if (!SystemAPI.TryGetSingletonEntity<TargetTag>(out var target)) return;
        state.Dependency = new GroundProbeJob
        {
            World = SystemAPI.GetSingleton<PhysicsWorldSingleton>().CollisionWorld,
            Target = SystemAPI.GetComponent<LocalTransform>(target).Position
        }.ScheduleParallel(state.Dependency);
    }
}

[BurstCompile]
[WithAll(typeof(PhysicsUnitTag))]
public partial struct GroundProbeJob : IJobEntity
{
    [ReadOnly] public CollisionWorld World;
    public float3 Target;

    void Execute(in LocalTransform transform, ref GroundProbeData probe)
    {
        float3 direction = Target - transform.Position;
        direction.y = 0;
        float3 sample = transform.Position + math.normalizesafe(direction) * 0.65f;
        var input = new RaycastInput
        {
            Start = sample + new float3(0, 0.25f, 0),
            End = sample - new float3(0, 1.25f, 0),
            Filter = new CollisionFilter
            {
                BelongsTo = Pr4_Layers.Probe,
                CollidesWith = Pr4_Layers.Ground,
                GroupIndex = 0
            }
        };
        probe.HasGround = World.CastRay(input, out Unity.Physics.RaycastHit hit);
        probe.HitPosition = probe.HasGround ? hit.Position : float3.zero;
        probe.CastCount++;
    }
}
