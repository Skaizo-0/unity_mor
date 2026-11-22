using Unity.Entities;
using UnityEngine;

// monobehaviour принимает нажатия и записывает чистые данные через entitymanager
// monobehaviour является управляемой стороной обмена он рисует кнопки и передает только данные а не исполняет массовую ecs логику
public class Practice5UI : MonoBehaviour
{
    // сохраняем мир которому принадлежит закешированный запрос чтобы не использовать запрос после смены мира
    World world;
    // entityquery выбирает единственный компонент команд запрос создается один раз на мир а не на каждую кнопку
    EntityQuery query;
    // флаг сообщает создали ли мы запрос и нужно ли его освобождать
    bool hasQuery;
    // сообщение относится к интерфейсу это не подтверждение фактического выполнения ecs команды
    string message = "";

    // ready проверяет доступность мира и единственность компонента команд возвращаемое bool управляет доступностью кнопок
    bool Ready()
    {
        // берем текущий игровой мир ecs он может еще отсутствовать во время загрузки
        var current = World.DefaultGameObjectInjectionWorld;
        // короткое замыкание или не дает обратиться к iscreated у null проверка защищает от работы до создания и после уничтожения мира
        if (current == null || !current.IsCreated) return false;
        // пересоздаем запрос если его еще не было либо сменился world например после повторного play
        if (!hasQuery || world != current)
        {
            // освобождаем прежний запрос только если его мир еще действителен
            Release();
            // запоминаем актуальный мир
            world = current;
            // создаем запрос по типу компонента typeof передает описание типа запрос не создает саму сущность
            query = world.EntityManager.CreateEntityQuery(typeof(Practice5Commands));
            // отмечаем владение запросом для последующего dispose
            hasQuery = true;
        }
        // кнопки доступны только при ровно одной сущности команд ноль означает ожидание а несколько означают неверную singleton конфигурацию
        return query.CalculateEntityCount() == 1;
    }

    // публичный метод можно вызвать кнопкой или интеграционным тестом без имитации мыши
    public void RequestRestore()
    {
        // повторно проверяем готовность непосредственно перед отправкой а не полагаемся только на визуальную блокировку
        if (!Ready()) return;
        // entitymanager дает доступ к компонентам выбранного мира из обычного monobehaviour
        var manager = world.EntityManager;
        // получаем entity с компонентом команд готовность выше гарантировала единственность на этом участке главного потока
        var entity = query.GetSingletonEntity();
        // getcomponentdata возвращает копию структуры а не изменяемую ссылку на компонент
        var commands = manager.GetComponentData<Practice5Commands>(entity);
        // устанавливаем запрос в копии не изменяем стамину юнитов прямо в интерфейсе
        commands.RestoreStamina = true;
        // записываем всю измененную структуру обратно без этой строки изменение локальной копии потерялось бы
        manager.SetComponentData(entity, commands);
        // показываем только факт отправки а не сообщение о завершении джобы
        message = "Запрос восстановления отправлен";
    }

    // отдельный публичный метод реализует второй сценарий создание новой entity а не изменение существующих характеристик
    public void RequestReinforcement()
    {
        // проверяем готовность перед записью счетчика
        if (!Ready()) return;
        // получаем менеджер того же мира
        var manager = world.EntityManager;
        // находим единственную сущность обмена
        var entity = query.GetSingletonEntity();
        // читаем копию текущих команд чтобы сохранить остальные поля при записи
        var commands = manager.GetComponentData<Practice5Commands>(entity);
        // плюс плюс добавляет один запрос подкрепления несколько нажатий накапливаются в целочисленном поле
        commands.Reinforcements++;
        // сохраняем копию в ecs система спавна обработает ее в одном из следующих обновлений
        manager.SetComponentData(entity, commands);
        // сообщаем пользователю об отправленном запросе
        message = "Запрос подкрепления отправлен";
    }

    // ongui может вызываться несколько раз за кадр кнопка возвращает true только при своем gui событии обычная отрисовка не должна сама отправлять команды
    void OnGUI()
    {
        // проверяем загрузку данных и поддерживаем закешированный запрос
        bool ready = Ready();
        // создаем небольшую область ui min ограничивает ширину размером экрана guilayout автоматически размещает кнопки
        GUILayout.BeginArea(new Rect(12, 12, Mathf.Min(320, Screen.width - 24), 160), GUI.skin.box);
        // сохраняем прежнее состояние доступности gui чтобы не испортить интерфейс других компонентов
        bool previousEnabled = GUI.enabled;
        // логическое и разрешает кнопки только если gui уже был активен и мир готов
        GUI.enabled = previousEnabled && ready;
        // button возвращает true при нажатии тогда вызываем метод записи запроса height задает высоту кнопки
        if (GUILayout.Button("Восстановить стамину", GUILayout.Height(40))) RequestRestore();
        // вторая кнопка вызывает отдельный сценарий подкрепления
        if (GUILayout.Button("Создать подкрепление", GUILayout.Height(40))) RequestReinforcement();
        // восстанавливаем исходную доступность gui после своих кнопок
        GUI.enabled = previousEnabled;
        // тернарный оператор выбирает сообщение либо ожидание загрузки здесь не читаем здоровье всех сущностей
        GUILayout.Label(ready ? message : "Ожидание загрузки мира ECS");
        // завершаем область интерфейса без изменения состояния игры
        GUILayout.EndArea();
        // после кнопок рисуем индикаторы над шариками это обратное чтение данных entity в gameobject интерфейс
        DrawStaminaBars();
    }

    // полоски только показывают компоненты и не позволяют менять стамину мышью
    // индикаторы не являются редактируемыми slider мышью они только показывают отношение current к max
    void DrawStaminaBars()
    {
        // для полосок заново проверяем живой текущий мир
        var current = World.DefaultGameObjectInjectionWorld;
        // camera main ищет активную камеру с тегом maincamera она нужна для перевода мировых координат в экранные
        var camera = Camera.main;
        // не рисуем полоски если нет мира либо камеры чтобы избежать недействительного доступа
        if (current == null || !current.IsCreated || camera == null) return;
        // получаем менеджер для чтения характеристик и позиций
        var manager = current.EntityManager;
        // using var освобождает временный query при выходе он выбирает физические юниты со стаминой и localtransform
        using var unitsQuery = manager.CreateEntityQuery(typeof(PhysicsUnitTag), typeof(StaminaData), typeof(Unity.Transforms.LocalTransform));
        // создаем временный nativearray идентификаторов allocator temp рассчитан на короткую жизнь using вызывает dispose
        using var units = unitsQuery.ToEntityArray(Unity.Collections.Allocator.Temp);
        // сохраняем цвет gui чтобы временная окраска полосок не повлияла на другие элементы
        Color previousColor = GUI.color;
        // перебираем видимые кандидаты на главном потоке это небольшая визуализация не массовая симуляция движения
        foreach (var unit in units)
        {
            // читаем локальную позицию юнита в нашей сцене корневые юниты без parent поэтому она совпадает с мировой для дочерних нужен world transform
            var position = manager.GetComponentData<Unity.Transforms.LocalTransform>(unit).Position;
            // поднимаем точку на 0.9 над центром шарика и проецируем камерой в экранные координаты z показывает расположение перед камерой
            var point = camera.WorldToScreenPoint(new Vector3(position.x, position.y + 0.9f, position.z));
            // пропускаем юнитов за камерой и за пределами окна через continue переходя к следующей итерации это не проверка скрытия стеной
            if (point.z <= 0 || point.x < 0 || point.x > Screen.width || point.y < 0 || point.y > Screen.height) continue;
            // читаем текущее значение стамины максимум и флаг отдыха
            var stamina = manager.GetComponentData<StaminaData>(unit);
            // тернарный оператор защищает деление на ноль clamp01 ограничивает долю диапазоном от нуля до единицы
            float fraction = stamina.Max > 0 ? Mathf.Clamp01(stamina.Current / stamina.Max) : 0;
            // прямоугольник шириной 76 центрируем над точкой экранная y идет снизу а gui y сверху поэтому используем screen height минус point y
            var rect = new Rect(point.x - 38, Screen.height - point.y, 76, 9);
            // задаем почти черный цвет фона с прозрачностью 0.9
            GUI.color = new Color(0.08f, 0.08f, 0.08f, 0.9f);
            // белая текстура умножается на gui color поэтому получаем однотонный темный фон
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            // выбираем желтый для отдыха иначе голубой это только цвет отображения
            GUI.color = stamina.IsExhausted ? Color.yellow : Color.cyan;
            // рисуем внутреннюю полоску с отступом один пиксель ее ширина пропорциональна fraction
            GUI.DrawTexture(new Rect(rect.x + 1, rect.y + 1, 74 * fraction, 7), Texture2D.whiteTexture);
            // возвращаем цвет перед выводом чисел
            GUI.color = previousColor;
            // интерполяция строки вставляет current и max формат f0 округляет только показ не изменяя ecs данные
            GUI.Label(new Rect(rect.x - 5, rect.y - 22, 95, 22), $"{stamina.Current:F0}/{stamina.Max:F0}");
        }
        // восстанавливаем цвет даже если массив пуст
        GUI.color = previousColor;
    }

    // release освобождает только ресурс запроса не уничтожая мир или игровые entity
    void Release()
    {
        // dispose допустим только если запрос был создан и его мир еще существует
        if (hasQuery && world != null && world.IsCreated) query.Dispose();
        // сбрасываем флаг чтобы следующий ready мог создать запрос снова
        hasQuery = false;
        // убираем ссылку на старый world
        world = null;
    }

    // короткая запись метода через стрелку освобождает запрос при отключении или уничтожении monobehaviour
    void OnDisable() => Release();
}
