using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

// компонент редактора запекает агента и настраивает начальное состояние его стейт машины на enableable компонентах
public class Practice6UnitAuthoring : MonoBehaviour
{
    // скорость перемещения агента по клеткам поля направлений
    public float speed = 4.5f;
    // радиус у цели внутри которого агент переходит в состояние атаки
    public float stoppingDistance = 1.3f;
    // максимальный запас выносливости агента
    public float maxStamina = 20f;
    // расход выносливости за секунду бега
    public float staminaDrainRate = 8f;
    // скорость восстановления выносливости за секунду отдыха
    public float staminaRecoveryRate = 10f;
    // период нанесения ударов в состоянии атаки
    public float attackInterval = 0.7f;

    class UnitBaker : Baker<Practice6UnitAuthoring>
    {
        public override void Bake(Practice6UnitAuthoring authoring)
        {
            // агент постоянно двигается поэтому получаем сущность с флагом dynamic
            Entity entity = GetEntity(TransformUsageFlags.Dynamic);
            // добавляем метку агента шестой практики
            AddComponent<Pr6UnitTag>(entity);
            // запекаем настройки скорости и радиуса остановки у цели
            AddComponent(entity, new Pr6MovementData
            {
                Speed = math.max(0.1f, authoring.speed),
                StoppingDistance = math.max(0.2f, authoring.stoppingDistance)
            });
            // запекаем параметры выносливости со стартовым полным запасом
            AddComponent(entity, new Pr6StaminaData
            {
                Current = math.max(1f, authoring.maxStamina),
                Max = math.max(1f, authoring.maxStamina),
                DrainRate = math.max(0.1f, authoring.staminaDrainRate),
                RecoveryRate = math.max(0.1f, authoring.staminaRecoveryRate)
            });
            // запекаем параметры атаки с нулевым счетчиком ударов
            AddComponent(entity, new Pr6AttackData
            {
                AttackInterval = math.max(0.1f, authoring.attackInterval),
                Timer = 0f,
                HitsDone = 0
            });
            // добавляем на сущность все три enableable компонента тега состояний стейт машины как показано в шпаргалке
            AddComponent(entity, new UnitMoveToTargetState());
            AddComponent(entity, new UnitRestState());
            AddComponent(entity, new UnitAttackState());
            // включаем только стартовое состояние движения к цели а состояния отдыха и атаки выключаем чтобы активен был ровно один стейт
            SetComponentEnabled<UnitMoveToTargetState>(entity, true);
            SetComponentEnabled<UnitRestState>(entity, false);
            SetComponentEnabled<UnitAttackState>(entity, false);
        }
    }
}
