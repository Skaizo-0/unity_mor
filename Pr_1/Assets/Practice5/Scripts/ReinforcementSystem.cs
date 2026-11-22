using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

// редкий спавн по кнопке не требует параллельного перебора
// burstcompile разрешает компиляцию системы без обращения к gameobject и managed событиям
[BurstCompile]
// помещаем обработку команды в simulationsystemgroup
[UpdateInGroup(typeof(SimulationSystemGroup))]
// структурное создание выполняется после фиксированных шагов физики а не внутри физической симуляции
[UpdateAfter(typeof(FixedStepSimulationSystemGroup))]
// задаем порядок обновления после системы восстановления это порядок систем а зависимости джобов отслеживаются отдельно
[UpdateAfter(typeof(RestoreStaminaSystem))]
// система isystem хранит игровую обработку запроса отдельно от monobehaviour
public partial struct ReinforcementSystem : ISystem
{
    // oncreate задает условия необходимые для запуска системы
    public void OnCreate(ref SystemState state)
    {
        // ждем появления singleton команды практики 5 поэтому в старых сценах система не работает
        state.RequireForUpdate<Practice5Commands>();
        // ждем существующее хранилище prefab из второй практики
        state.RequireForUpdate<SpawnerPrefabData>();
    }

    // burst допустим потому что внутри нет прямых вызовов интерфейса или других классов gameobject
    [BurstCompile]
    // onupdate проверяет накопленные запросы и записывает команды создания
    public void OnUpdate(ref SystemState state)
    {
        // получаем доступ к единственному компоненту команд с возможностью изменения
        var commands = SystemAPI.GetSingletonRW<Practice5Commands>();
        // читаем число нажатий ожидающих обработки
        int count = commands.ValueRO.Reinforcements;
        // если счетчик пуст выходим без создания буфера и юнитов
        if (count <= 0) return;
        // читаем prefab entity из singleton хранилища из второй практики не ищем gameobject префаб в системе
        Entity prefab = SystemAPI.GetSingleton<SpawnerPrefabData>().EnemyPrefab;
        // entity null это пустой идентификатор exists проверяет что prefab еще существует оператор или допускает выход при любом нарушении
        if (prefab == Entity.Null || !state.EntityManager.Exists(prefab)) return;
        // копируем структуру генератора из компонента вызовы nextfloat изменят именно эту локальную копию
        var random = commands.ValueRO.Random;
        // создаем буфер отложенных команд с аллокатором мира его память обслуживает мир это не allocator persistent
        var ecb = new EntityCommandBuffer(state.WorldUpdateAllocator);
        // цикл выполняет по одному созданию на накопленный запрос i начинается с нуля и увеличивается до count не включая count
        for (int i = 0; i < count; i++)
        {
            // слева от цели есть непрерывный пол поэтому подкрепление гарантированно может добежать
            // выбираем случайную точку в фиксированном прямоугольнике слева от начала координат y 0.5 задает высоту центра сферы это привязка к текущему расположению пола
            float3 position = new float3(random.NextFloat(-14f, -10f), 0.5f, random.NextFloat(-3f, 3f));
            // instantiate записывает создание копии prefab и возвращает временный entity для команд того же ecb настоящее создание произойдет в playback
            Entity unit = ecb.Instantiate(prefab);
            // записываем новый localtransform компонент уже должен существовать на prefab fromposition также задает единичный масштаб и стандартный поворот
            ecb.SetComponent(unit, LocalTransform.FromPosition(position));
        }
        // сохраняем измененный random обратно чтобы следующее нажатие не повторяло одну и ту же последовательность с начала
        commands.ValueRW.Random = random;
        // обнуляем ожидающий счетчик чтобы запросы не повторились в следующем обновлении
        commands.ValueRW.Reinforcements = 0;
        // прибавляем количество запрошенных созданий к диагностике эта запись происходит до playback
        commands.ValueRW.SpawnExecutions += count;
        // запись в singleton завершена до структурных изменений которые могут инвалидировать ссылки
        // применяем команды к entitymanager только после работы со ссылкой singleton структурные изменения могут инвалидировать прежние ссылки на компоненты
        ecb.Playback(state.EntityManager);
    }
}
