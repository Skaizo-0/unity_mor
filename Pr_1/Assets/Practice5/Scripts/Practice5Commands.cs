using Unity.Entities;
using Unity.Mathematics;

// данные обмена между обычным интерфейсом и ecs без ссылок на gameobject
// структура icomponentdata хранит только данные обмена без ссылок на monobehaviour singleton получается потому что в сцене есть ровно одна сущность с этим компонентом
public struct Practice5Commands : IComponentData
{
    // true означает ожидающий запрос восстановления несколько нажатий до обработки объединяются в одно восстановление
    public bool RestoreStamina;
    // счетчик ожидающих подкреплений в отличие от bool позволяет сохранить несколько нажатий до обновления системы
    public int Reinforcements;
    // генератор dots хранит изменяемое состояние после случайного выбора его нужно записать обратно
    public Unity.Mathematics.Random Random;
    // диагностический счетчик обработанных запросов восстановления это не число вылеченных юнитов
    public int RestoreExecutions;
    // диагностическое число созданных по запросам подкреплений автоматические волны здесь не учитываются
    public int SpawnExecutions;
}
