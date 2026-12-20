using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

// система обрабатывает запросы интерфейса на перемещение общей цели и спавн новых агентов до пересчета flow field
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(FixedStepSimulationSystemGroup))]
[UpdateBefore(typeof(FlowFieldBuildSystem))]
public partial struct Practice6CommandSystem : ISystem
{
    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<Practice6Config>();
        state.RequireForUpdate<Practice6Commands>();
        state.RequireForUpdate<Pr6TargetTag>();
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        var commandsRW = SystemAPI.GetSingletonRW<Practice6Commands>();
        Entity targetEntity = SystemAPI.GetSingletonEntity<Pr6TargetTag>();
        var targetTransformRW = SystemAPI.GetComponentRW<LocalTransform>(targetEntity);

        // если нажата кнопка смены позиции цели переносим ее в следующую точку за перегородками лабиринта
        if (commandsRW.ValueRO.CycleTargetPosition)
        {
            commandsRW.ValueRW.CycleTargetPosition = false;
            int nextPreset = (commandsRW.ValueRO.TargetPresetIndex + 1) % 4;
            commandsRW.ValueRW.TargetPresetIndex = nextPreset;
            // сразу после записи новой позиции flowfieldbuildsystem заметит смену клетки цели и перестроит поле направлений
            targetTransformRW.ValueRW.Position = GetTargetPresetPosition(nextPreset);
        }

        int spawnCount = commandsRW.ValueRO.SpawnRequests;
        if (spawnCount <= 0) return;

        Entity prefab = commandsRW.ValueRO.UnitPrefab;
        // если префаб отсутствует или на нем нет нужных тегов состояний сбрасываем запросы без исключения в playback
        if (prefab == Entity.Null
            || !state.EntityManager.Exists(prefab)
            || !state.EntityManager.HasComponent<UnitMoveToTargetState>(prefab))
        {
            commandsRW.ValueRW.SpawnRequests = 0;
            return;
        }

        float3 targetPos = targetTransformRW.ValueRO.Position;
        var random = commandsRW.ValueRO.Random;
        var ecb = new EntityCommandBuffer(state.WorldUpdateAllocator);
        // для 3d персонажа с анимацией ноги стоят на нуле а для шарика центр поднят на 0.5
        float spawnY = state.EntityManager.HasComponent<UnitAnimationState>(prefab) ? 0f : 0.5f;

        // создаем запрошенное количество агентов в стартовой зоне противоположной текущему положению цели
        for (int i = 0; i < spawnCount; i++)
        {
            // если цель справа спавним агентов слева за стенами иначе справа чтобы путь всегда шел в обход препятствий
            float baseX = targetPos.x >= 0f ? -9.5f : 9.5f;
            float baseZ = targetPos.z >= 0f ? -7.5f : 7.5f;
            float3 spawnPos = new float3(
                baseX + random.NextFloat(-1.5f, 1.5f),
                spawnY,
                baseZ + random.NextFloat(-1.5f, 1.5f));

            Entity unit = ecb.Instantiate(prefab);
            // задаем позицию и масштаб шарика агента 0.8 чтобы он свободно проходил по коридорам сетки с клеткой 1 метр
            ecb.SetComponent(unit, LocalTransform.FromPositionRotationScale(spawnPos, quaternion.identity, 0.8f));
            // явно активируем начальное состояние бега к цели и выключаем остальные теги состояний
            ecb.SetComponentEnabled<UnitMoveToTargetState>(unit, true);
            ecb.SetComponentEnabled<UnitRestState>(unit, false);
            ecb.SetComponentEnabled<UnitAttackState>(unit, false);
        }

        // сохраняем состояние генератора случайных чисел и обнуляем счетчик до воспроизведения буфера команд
        commandsRW.ValueRW.Random = random;
        commandsRW.ValueRW.SpawnRequests = 0;
        ecb.Playback(state.EntityManager);
    }

    // четыре угловые позиции цели разделенные стенами чтобы при каждом переключении агенты огибали препятствия по новому маршруту
    static float3 GetTargetPresetPosition(int index)
    {
        switch (index)
        {
            case 0: return new float3(9f, 0.5f, 7f);
            case 1: return new float3(-9f, 0.5f, 8f);
            case 2: return new float3(9f, 0.5f, -8f);
            default: return new float3(-9f, 0.5f, -7f);
        }
    }
}
