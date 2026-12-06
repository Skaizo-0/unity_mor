using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;
using UnityEngine;

// интеграционный редакторский тест проверяет навигационную сетку flow field и все переходы enableable стейт машины
public static class Practice6IntegrationTest
{
    public static void Run()
    {
        var previousWorld = World.DefaultGameObjectInjectionWorld;
        // создаем изолированный тестовый мир со стандартными группами систем включая физику для проверки checkbox и boxcast
        using var world = new World("Practice6 integration test");
        DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(
            world,
            DefaultWorldInitialization.GetAllSystems(WorldSystemFilterFlags.Default));
        World.DefaultGameObjectInjectionWorld = world;

        GameObject uiGo = null;
        BlobAssetReference<Unity.Physics.Collider> wallBlob = default;
        BlobAssetReference<Unity.Physics.Collider> swampBlob = default;

        try
        {
            // проверяем что у заготовленного префаба есть действительная ссылка на practice6unitauthoring без missing script
            var prefabAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(Practice6SceneSetup.UnitPrefabPath);
            if (prefabAsset == null || prefabAsset.GetComponent<Practice6UnitAuthoring>() == null)
            {
                throw new System.Exception("Pr6Unit.prefab is missing Practice6UnitAuthoring script reference");
            }

            var em = world.EntityManager;

            // создаем сущность сетки 12x12 с началом в (-6, -6) и шагом 1 метр
            Entity gridEntity = em.CreateEntity(
                typeof(Practice6Config),
                typeof(PhysicsStep),
                typeof(FlowFieldGridData),
                typeof(Practice6Commands));
            em.SetComponentData(gridEntity, PhysicsStep.Default);
            em.SetComponentData(gridEntity, new FlowFieldGridData
            {
                Origin = new float2(-6f, -6f),
                Width = 12,
                Height = 12,
                CellSize = 1f,
                LastTargetCell = new int2(-1, -1)
            });

            var cells = em.AddBuffer<FlowFieldCell>(gridEntity);
            cells.ResizeUninitialized(144);
            for (int i = 0; i < 144; i++)
            {
                cells[i] = new FlowFieldCell
                {
                    Walkable = true,
                    CostMultiplier = 1,
                    BestCost = int.MaxValue
                };
            }

            // создаем вертикальную стену перекрывающую центр от z = -6 до z = +2 чтобы прямой путь слева направо был закрыт
            wallBlob = Unity.Physics.BoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Size = new float3(2f, 2f, 8f),
                    Orientation = quaternion.identity
                },
                new CollisionFilter
                {
                    BelongsTo = Pr6Layers.Obstacle,
                    CollidesWith = Pr6Layers.NavQuery
                });

            Entity wallEntity = em.CreateEntity(typeof(Pr6ObstacleTag), typeof(LocalTransform), typeof(LocalToWorld), typeof(PhysicsCollider));
            em.SetComponentData(wallEntity, LocalTransform.FromPosition(new float3(0f, 1f, -2f)));
            em.SetComponentData(wallEntity, new LocalToWorld { Value = float4x4.Translate(new float3(0f, 1f, -2f)) });
            em.SetComponentData(wallEntity, new PhysicsCollider { Value = wallBlob });
            em.AddSharedComponent(wallEntity, new PhysicsWorldIndex { Value = 0 });

            // создаем участок неудобной поверхности болота чтобы проверить удвоение цены входа через checkbox
            swampBlob = Unity.Physics.BoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Size = new float3(2f, 1f, 2f),
                    Orientation = quaternion.identity
                },
                new CollisionFilter
                {
                    BelongsTo = Pr6Layers.SlowSurface,
                    CollidesWith = Pr6Layers.NavQuery
                });

            Entity swampEntity = em.CreateEntity(typeof(Pr6ObstacleTag), typeof(LocalTransform), typeof(LocalToWorld), typeof(PhysicsCollider));
            em.SetComponentData(swampEntity, LocalTransform.FromPosition(new float3(-3f, 0.5f, 3f)));
            em.SetComponentData(swampEntity, new LocalToWorld { Value = float4x4.Translate(new float3(-3f, 0.5f, 3f)) });
            em.SetComponentData(swampEntity, new PhysicsCollider { Value = swampBlob });
            em.AddSharedComponent(swampEntity, new PhysicsWorldIndex { Value = 0 });

            // создаем общую цель справа за стеной в точке (4, 0.5, -2)
            Entity targetEntity = em.CreateEntity(typeof(Pr6TargetTag), typeof(LocalTransform));
            em.SetComponentData(targetEntity, LocalTransform.FromPosition(new float3(4f, 0.5f, -2f)));

            // создаем агента слева за стеной в точке (-4, 0.5, -2) и включаем только стартовый тег бега
            Entity unit = CreateTestUnit(em, new float3(-4f, 0.5f, -2f));

            // делаем также заготовку префаба для проверки спавна через интерфейс
            Entity prefab = em.Instantiate(unit);
            em.AddComponent<Prefab>(prefab);
            em.SetComponentData(gridEntity, new Practice6Commands
            {
                UnitPrefab = prefab,
                Random = new Unity.Mathematics.Random(777u)
            });

            // обновляем группу инициализации физики чтобы buildphysicsworld поместил стену и болото в collisionworld
            var physicsInitGroup = world.GetExistingSystemManaged<PhysicsInitializeGroup>();
            physicsInitGroup.Update();
            em.CompleteAllTrackedJobs();

            // запускаем построение навигационной сетки и поля направлений flow field
            var flowSystem = world.GetOrCreateSystem<FlowFieldBuildSystem>();
            flowSystem.Update(world.Unmanaged);
            em.CompleteAllTrackedJobs();

            var gridAfterBuild = em.GetComponentData<FlowFieldGridData>(gridEntity);
            var builtCells = em.GetBuffer<FlowFieldCell>(gridEntity);

            // проверяем что клетка внутри стены помечена непроходимой а клетка болота получила множитель цены 2
            FlowFieldCell wallCell = builtCells[FlowFieldGridHelper.ToFlatIndex(new int2(6, 4), 12)];
            FlowFieldCell swampCell = builtCells[FlowFieldGridHelper.ToFlatIndex(new int2(3, 9), 12)];
            FlowFieldCell startCell = builtCells[FlowFieldGridHelper.ToFlatIndex(new int2(2, 4), 12)];
            bool gridChecksOk = gridAfterBuild.IsTopologyBuilt
                && gridAfterBuild.IsFieldBuilt
                && !wallCell.Walkable
                && swampCell.CostMultiplier == 2
                && startCell.BestCost > 0
                && startCell.BestCost < int.MaxValue
                && startCell.Direction.y > 0.1f;

            // пошагово симулируем движение отдых и атаку проверяя все переходы стейт машины и обход стены
            var cmdSystem = world.GetOrCreateSystem<Practice6CommandSystem>();
            var moveSystem = world.GetOrCreateSystem<UnitMoveStateSystem>();
            var restSystem = world.GetOrCreateSystem<UnitRestStateSystem>();
            var attackSystem = world.GetOrCreateSystem<UnitAttackStateSystem>();

            bool sawRestState = false;
            bool sawReturnToMoveFromRest = false;
            bool sawAttackState = false;
            bool neverEnteredWall = true;

            for (int step = 0; step < 320; step++)
            {
                world.SetTime(new Unity.Core.TimeData((step + 1) * 0.05, 0.05f));
                flowSystem.Update(world.Unmanaged);
                moveSystem.Update(world.Unmanaged);
                restSystem.Update(world.Unmanaged);
                attackSystem.Update(world.Unmanaged);
                em.CompleteAllTrackedJobs();

                bool inMove = em.IsComponentEnabled<UnitMoveToTargetState>(unit);
                bool inRest = em.IsComponentEnabled<UnitRestState>(unit);
                bool inAttack = em.IsComponentEnabled<UnitAttackState>(unit);

                // в каждый момент времени у сущности должен быть включен ровно один enableable тег состояния
                int enabledStatesCount = (inMove ? 1 : 0) + (inRest ? 1 : 0) + (inAttack ? 1 : 0);
                if (enabledStatesCount != 1)
                {
                    throw new System.Exception($"Expected exactly 1 active state tag, got {enabledStatesCount}");
                }

                if (inRest) sawRestState = true;
                if (sawRestState && inMove) sawReturnToMoveFromRest = true;
                if (inAttack) sawAttackState = true;

                // проверяем что агент идет в обход стены и ни на одном шаге не заходит внутрь непроходимой клетки
                float3 pos = em.GetComponentData<LocalTransform>(unit).Position;
                int2 c = math.clamp(FlowFieldGridHelper.WorldToCell(pos, in gridAfterBuild), new int2(0, 0), new int2(11, 11));
                if (!em.GetBuffer<FlowFieldCell>(gridEntity)[FlowFieldGridHelper.ToFlatIndex(c, 12)].Walkable)
                {
                    neverEnteredWall = false;
                }

                if (sawAttackState && em.GetComponentData<Pr6AttackData>(unit).HitsDone >= 1)
                {
                    break;
                }
            }

            // проверяем реакцию на перенос цели через ui агент должен выйти из состояния атаки обратно в состояние движения
            uiGo = new GameObject("Practice6 Test UI");
            var ui = uiGo.AddComponent<Practice6UI>();
            ui.RequestCycleTarget();
            ui.RequestSpawn(2);

            world.SetTime(new Unity.Core.TimeData(20.0, 0.05f));
            cmdSystem.Update(world.Unmanaged);
            flowSystem.Update(world.Unmanaged);
            moveSystem.Update(world.Unmanaged);
            restSystem.Update(world.Unmanaged);
            attackSystem.Update(world.Unmanaged);
            em.CompleteAllTrackedJobs();

            bool rebuiltOnTargetMove = em.GetComponentData<FlowFieldGridData>(gridEntity).BuildCount >= 2;
            bool switchedAttackToMove = em.IsComponentEnabled<UnitMoveToTargetState>(unit)
                && !em.IsComponentEnabled<UnitAttackState>(unit);

            using var allUnitsQuery = em.CreateEntityQuery(typeof(Pr6UnitTag));
            bool spawnedReinforcements = allUnitsQuery.CalculateEntityCount() == 3;

            Debug.Log(
                $"PRACTICE6_INTEGRATION grid={gridChecksOk} neverWall={neverEnteredWall} " +
                $"rest={sawRestState} restToMove={sawReturnToMoveFromRest} attack={sawAttackState} " +
                $"rebuild={rebuiltOnTargetMove} attackToMove={switchedAttackToMove} spawn={spawnedReinforcements}");

            if (!gridChecksOk || !neverEnteredWall || !sawRestState || !sawReturnToMoveFromRest
                || !sawAttackState || !rebuiltOnTargetMove || !switchedAttackToMove || !spawnedReinforcements)
            {
                throw new System.Exception("Practice6 integration verification failed");
            }
        }
        finally
        {
            if (uiGo != null) Object.DestroyImmediate(uiGo);
            if (wallBlob.IsCreated) wallBlob.Dispose();
            if (swampBlob.IsCreated) swampBlob.Dispose();
            World.DefaultGameObjectInjectionWorld = previousWorld;
        }
    }

    static Entity CreateTestUnit(EntityManager em, float3 pos)
    {
        Entity u = em.CreateEntity(
            typeof(Pr6UnitTag),
            typeof(LocalTransform),
            typeof(Pr6MovementData),
            typeof(Pr6StaminaData),
            typeof(Pr6AttackData),
            typeof(UnitMoveToTargetState),
            typeof(UnitRestState),
            typeof(UnitAttackState));

        em.SetComponentData(u, LocalTransform.FromPosition(pos));
        em.SetComponentData(u, new Pr6MovementData { Speed = 5f, StoppingDistance = 1.2f });
        em.SetComponentData(u, new Pr6StaminaData { Current = 8f, Max = 10f, DrainRate = 8f, RecoveryRate = 12f });
        em.SetComponentData(u, new Pr6AttackData { AttackInterval = 0.2f, Timer = 0f, HitsDone = 0 });

        em.SetComponentEnabled<UnitMoveToTargetState>(u, true);
        em.SetComponentEnabled<UnitRestState>(u, false);
        em.SetComponentEnabled<UnitAttackState>(u, false);
        return u;
    }
}
