// подключаем allocator для временного нативного массива сущностей
using Unity.Collections;
// подключаем мир ecs entitymanager и entity
using Unity.Entities;
// подключаем monobehaviour и непосредственный интерфейс guilayout
using UnityEngine;

// обычный monobehaviour рисует ui на главном потоке и не является ecs системой
public class Pr_4UI : MonoBehaviour
// открываем блок предыдущего объявления или условия
{
    // ongui вызывается unity для событий интерфейса в одном кадре может вызываться несколько раз поэтому здесь только читаем игру
    void OnGUI()
    // открываем блок предыдущего объявления или условия
    {
        // получаем основной ecs world из обычного monobehaviour
        var world = World.DefaultGameObjectInjectionWorld;
        // проверяем null и iscreated чтобы не обращаться к еще не созданному или уже уничтоженному миру
        if (world == null || !world.IsCreated) return;
        // entitymanager дает доступ к компонентам и запросам этого мира
        var manager = world.EntityManager;
        // using var освобождает запрос при выходе из метода typeof передает типы запрос находит сущности со всеми четырьмя компонентами
        using var query = manager.CreateEntityQuery(typeof(PhysicsUnitTag), typeof(HealthData), typeof(StaminaData), typeof(GroundProbeData));
        // создаем временный nativearray с идентификаторами найденных юнитов allocator temp рассчитан на короткую жизнь using var вызывает dispose
        using var units = query.ToEntityArray(Allocator.Temp);
     
        // beginarea открывает область интерфейса rect задает x y ширину и высоту min ограничивает ширину окном skin box рисует фон
        GUILayout.BeginArea(new Rect(12, 12, Mathf.Min(Screen.width - 24, 300), 155), GUI.skin.box);
        // label выводит строку оператор плюс присоединяет число найденных юнитов к тексту
        GUILayout.Label("Юнитов: " + units.Length);
        // entity null это специальный пустой идентификатор выбранного юнита пока нет
        Entity selected = Entity.Null;
        // foreach последовательно проходит по временно собранным entity это интерфейс а не параллельная игровая логика
        foreach (var unit in units)
        // открываем блок предыдущего объявления или условия
        {
            // getcomponentdata читает копию результатов луча выбранного юнита
            var probe = manager.GetComponentData<GroundProbeData>(unit);
            // если еще никого не выбрали сохраняем первого кандидата как запасной вариант
            if (selected == Entity.Null) selected = unit;
            // предпочитаем первого юнита с полом под лучом break прекращает поиск поэтому это не постоянное отслеживание одного и того же шарика
            if (probe.HasGround) { selected = unit; break; }
        // закрываем текущий блок фигурные скобки задают границы области кода
        }
        // выводим характеристики только если найден хотя бы один юнит
        if (selected != Entity.Null)
        // открываем блок предыдущего объявления или условия
        {
            // читаем текущую и максимальную величину здоровья
            var health = manager.GetComponentData<HealthData>(selected);
            // читаем текущую стамину максимум и состояние истощения
            var stamina = manager.GetComponentData<StaminaData>(selected);
            // повторно читаем диагностику уже выбранного entity для отображения статуса
            var probe = manager.GetComponentData<GroundProbeData>(selected);
            // знак доллара включает интерполяцию строки фигурные скобки вставляют entity index символ решетки является обычным текстом
            GUILayout.Label($"Один из юнитов — #{selected.Index}");
            // интерполяция подставляет здоровье формат f0 выводит число без цифр после десятичного разделителя это округление только отображения
            GUILayout.Label($"Здоровье: {health.Current:F0} / {health.Max:F0}");
            // выводим стамину тем же способом числовые данные в ecs не округляем
            GUILayout.Label($"Стамина: {stamina.Current:F0} / {stamina.Max:F0}");
            // вложенные тернарные операторы выбирают один текст сначала проверяем отсутствие пола затем отдых затем цель иначе бег
            GUILayout.Label(!probe.HasGround ? "Нет пола" : stamina.IsExhausted ? "Отдых" : probe.AtTarget ? "У цели" : "Бег");
        // закрываем текущий блок фигурные скобки задают границы области кода
        }
        // else выводит сообщение когда запрос не нашел живых юнитов это также возможно до загрузки subscene
        else GUILayout.Label("Нет живых юнитов");
        // закрываем область начатую beginarea чтобы следующие элементы ui не попали в эту рамку
        GUILayout.EndArea();
    // закрываем текущий блок фигурные скобки задают границы области кода
    }
// закрываем текущий блок фигурные скобки задают границы области кода
}
