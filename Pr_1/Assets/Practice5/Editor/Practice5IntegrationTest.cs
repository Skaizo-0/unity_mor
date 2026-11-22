using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;

// изолированная проверка игровых систем и публичных методов кнопок без загрузки subscene
// редакторский тест проверяет обмен и системы в изолированном мире а не изображение камеры и физические контакты
public static class Practice5IntegrationTest
{
    // точка запуска теста через executemethod не запускается автоматически в игре
    public static void Run()
    {
        // запоминаем прежний default world чтобы восстановить после теста
        var previous = World.DefaultGameObjectInjectionWorld;
        // создаем временный мир using var освобождает его при выходе в том числе при исключении
        using var world = new World("Practice5 integration test");
        // временно направляем monobehaviour к тестовому миру вместо игрового
        World.DefaultGameObjectInjectionWorld = world;
        // ссылку на тестовый gameobject сохраняем для очистки в finally
        GameObject go = null;
        // try гарантирует переход к finally даже если проверка завершится исключением
        try
        {
            // получаем менеджер временного мира
            var em = world.EntityManager;
            // создаем единственную сущность команд вручную без baking
            var command = em.CreateEntity(typeof(Practice5Commands));
            // задаем ненулевой seed генератора остальные команды изначально пусты
            em.SetComponentData(command, new Practice5Commands { Random = new Unity.Mathematics.Random(12345) });
            // создаем минимального тестового юнита без реальной физической симуляции
            var unit = em.CreateEntity(typeof(PhysicsUnitTag), typeof(StaminaData), typeof(HealthData), typeof(LocalTransform));
            // задаем истощение чтобы увидеть изменение после кнопки
            em.SetComponentData(unit, new StaminaData { Current = 0, Max = 50, IsExhausted = true });
            // задаем живое здоровье чтобы юнит проходил фильтр восстановления
            em.SetComponentData(unit, new HealthData { Current = 100, Max = 100 });
            // задаем единичный transform
            em.SetComponentData(unit, LocalTransform.Identity);
            // делаем копию юнита как основу тестового prefab
            var prefab = em.Instantiate(unit);
            // помечаем копию prefab чтобы обычный запрос юнитов ее исключал
            em.AddComponent<Prefab>(prefab);
            // создаем хранилище prefab как в игре
            var holder = em.CreateEntity(typeof(SpawnerPrefabData));
            // сохраняем ссылку на тестовую заготовку
            em.SetComponentData(holder, new SpawnerPrefabData { EnemyPrefab = prefab });
            // создаем настоящий gameobject для проверки monobehaviour стороны
            go = new GameObject("Test UI");
            // добавляем тот же класс ui который используют кнопки
            var ui = go.AddComponent<Practice5UI>();
            // вызываем тот же публичный метод что вызывает кнопка восстановления
            ui.RequestRestore();
            // создаем систему если нужно и обновляем ее вручную в временном мире
            world.GetOrCreateSystem<RestoreStaminaSystem>().Update(world.Unmanaged);
            // дожидаемся результата джобы перед проверкой компонентов это синхронизация теста
            em.CompleteAllTrackedJobs();
            // читаем стамину после обработки
            var stamina = em.GetComponentData<StaminaData>(unit);
            // читаем сброшенный запрос и диагностический счетчик
            var commands = em.GetComponentData<Practice5Commands>(command);
            // логическое и требует одновременно полный запас снятое истощение сброшенный запрос и один принятый вызов
            bool restore = stamina.Current == 50 && !stamina.IsExhausted && !commands.RestoreStamina && commands.RestoreExecutions == 1;
            // создаем запрос юнитов без prefab для проверки количества
            using var query = em.CreateEntityQuery(typeof(PhysicsUnitTag));
            // запоминаем число живых экземпляров до подкрепления
            int before = query.CalculateEntityCount();
            // вызываем тот же метод что вторая кнопка
            ui.RequestReinforcement();
            // обновляем ecs систему подкрепления вручную
            world.GetOrCreateSystem<ReinforcementSystem>().Update(world.Unmanaged);
            // ждем отслеживаемые задачи перед чтением результатов
            em.CompleteAllTrackedJobs();
            // повторно читаем команды а не используем старую копию
            commands = em.GetComponentData<Practice5Commands>(command);
            // проверяем увеличение числа юнитов на один сброс запроса и счетчик спавна
            bool spawn = query.CalculateEntityCount() == before + 1 && commands.Reinforcements == 0 && commands.SpawnExecutions == 1;
            // обновляем спавн повторно уже без новых нажатий
            world.GetOrCreateSystem<ReinforcementSystem>().Update(world.Unmanaged);
            // проверяем что без нового запроса второй экземпляр не появился
            bool consumed = query.CalculateEntityCount() == before + 1;
            // выводим три результата в лог
            Debug.Log($"PRACTICE5_INTEGRATION restore={restore} spawn={spawn} oneShot={consumed}");
            // если любой результат ложен бросаем исключение чтобы batch проверка не сообщала ложный успех
            if (!restore || !spawn || !consumed) throw new System.Exception("Practice5 integration failed");
        }
        // finally выполняется независимо от успешности теста
        finally
        {
            // удаляем временный gameobject это освобождает и его запрос ui
            if (go != null) Object.DestroyImmediate(go);
            // возвращаем прежний default world чтобы тест не оставил измененное глобальное состояние
            World.DefaultGameObjectInjectionWorld = previous;
        }
    }
}
