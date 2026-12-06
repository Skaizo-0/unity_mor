# Практика 6 (Unity DOTS ECS): Полный разбор теории, кода и шпаргалка к защите

> Файл сверстан специально для чтения с телефона: короткие абзацы, списки вместо широких таблиц, код разбит на небольшие блоки, и после каждого блока — разбор простым языком.

---

# ЧАСТЬ 1. ОБЩАЯ ТЕОРИЯ (ОТ ПРОСТОГО К СЛОЖНОМУ)

## 1.1. Почему в DOTS нельзя взять обычный NavMeshAgent?

В обычном Unity мы просто вешаем компонент `NavMeshAgent` на персонажа и пишем `agent.SetDestination(target)`.

В **Unity DOTS (ECS)** так сделать нельзя, потому что:
- `NavMeshAgent` — это **класс (MonoBehaviour)**, работающий в управляемой памяти C# на главном потоке.
- DOTS ECS работает с неуправляемыми структурами (`struct`), упакованными в плотные куски памяти (**чанки**), и компилирует вычисления в быстрый машинный код через **Burst** на рабочих потоках.
- Поэтому в DOTS навигацию и машину состояний пишут на чистых структурах и системах ECS.

---

## 1.2. A* против Flow Field — в чём разница и почему у нас Flow Field?

Представь карту, по которой бегут агенты (шарики) к цели (красному кубу).

### Как работает A* (А-звёздочка)
- Берётся **один конкретный агент** (точка А) и **его цель** (точка Б).
- Алгоритм ищет кратчайший путь от А до Б и сохраняет список точек (маршрут) **лично для этого агента**.
- Если 100 агентов бегут к разным точкам — A* отличный выбор.
- Если 100 агентов бегут к **одной общей базе**, A* придётся запустить **100 раз** — по разу для каждого агента.

### Как работает Flow Field (Поле направлений)
- Представь, что ты вылил ведро воды прямо на **цель** (красный куб), и вода потекла во все стороны по коридорам лабиринта, огибая стены.
- Мы запоминаем в каждой клетке пола:
  1. **Сколько «шагов» (стоимость) от этой клетки до цели**.
  2. **Стрелку (вектор `Direction`)** — в какую соседнюю клетку шагнуть, чтобы стать ближе к цели.
- Делается это **ОДИН РАЗ** на всю карту!
- После этого агенту вообще не нужен свой список точек пути. Хоть 1 агент, хоть 10 000 агентов: каждый просто смотрит «в какой клетке пола я сейчас стою?» → читает готовую стрелку этой клетки → идёт туда.

### Почему для нашего проекта выбран именно Flow Field?
В нашем проекте с 1-й по 6-ю практику волны и группы юнитов бегут к **одной общей цели (`Target`)**.
- **Flow Field** идеально подходит под задачу «много агентов → одна цель».
- При нажатии кнопки «Переместить цель» поле пересчитывается **один раз**, и вся толпа мгновенно меняет направление.

---

## 1.3. Словарь «страшных слов» простыми словами

Если слова *сущности, буферы, маски, кучи, очереди, лукапы* путают — вот что это такое на бытовых аналогиях.

### 1) Сущности (`Entity`) — какие именно живут в нашей сцене?
`Entity` — это просто **ID (номер)** объекта в базе данных ECS. К этому номеру приклеены наборы данных (компоненты `struct`).

В сцене `Practice6SubScene` живут ровно **4 вида сущностей**:
1. **Сущность-сетка (1 штука, синглтон)** — невидимый «мозг» карты. На ней висят:
   - `Practice6Config` (метка «мы в 6-й практике»);
   - `FlowFieldGridData` (размеры сетки `24×24`, размер клетки `1 м`, флаг «построена ли сетка»);
   - `DynamicBuffer<FlowFieldCell>` (сами 576 клеток поля);
   - `Practice6Commands` (кнопки из UI: сколько юнитов заспавнить, двигать ли цель);
   - `PhysicsStep` (настройка физического мира).
2. **Сущности-препятствия (4 штуки: 3 стены + 1 болото)** — на каждой висят:
   - `Pr6ObstacleTag` (метка препятствия);
   - `PhysicsCollider` (коробка коллайдера стены или болота);
   - `LocalTransform` (где стоит стена).
3. **Сущность-цель (1 штука, синглтон)** — красный куб. На ней висят:
   - `Pr6TargetTag` (метка цели);
   - `LocalTransform` (координаты цели).
4. **Сущности-агенты (4 стартовых + сколько заспавнишь кнопкой)** — синие шарики. На каждом висят:
   - `Pr6UnitTag` (метка агента);
   - `LocalTransform` (позиция и поворот шарика);
   - `Pr6MovementData` (скорость и радиус остановки);
   - `Pr6StaminaData` (выносливость);
   - `Pr6AttackData` (таймер и счётчик ударов);
   - **3 включаемых тега состояний:** `UnitMoveToTargetState`, `UnitRestState`, `UnitAttackState`.

*Синглтон (`Singleton`)* в ECS — это не какой-то особый класс, а просто компонент, который гарантированно есть **ровно у одной сущности в сцене** (например, у нас одна сетка и одна цель). Тогда его легко достать одной строчкой `SystemAPI.GetSingletonEntity<...>()`.

---

### 2) Динамический буфер (`DynamicBuffer<FlowFieldCell>`)
Обычный компонент (`IComponentData`) хранит фиксированный набор полей (например, 3 числа). В него нельзя положить массив `FlowFieldCell[]`, потому что в Burst нельзя использовать обычные C#-массивы.

**`DynamicBuffer<T>`** — это **неуправляемый список (массив), приклеенный прямо к сущности**.
- У нас на единственной сущности сетки приклеен `DynamicBuffer<FlowFieldCell>` длиной `24 × 24 = 576` элементов.
- Почему он одномерный, если сетка двумерная (`x` и `z`)?
  Потому что двумерную таблицу легко вытянуть в одну строчку по формуле:
  **`индекс = z * ширина + x`**
  Например, при ширине `24`:
  - клетка `(0, 0)` → индекс `0`
  - клетка `(5, 0)` → индекс `5`
  - клетка `(0, 1)` → индекс `24`
  - клетка `(3, 2)` → индекс `2 * 24 + 3 = 51`
- А обратный перевод из линейного индекса `i` в `(x, z)`:
  - `x = i % ширина` (остаток от деления)
  - `z = i / ширина` (целочисленное деление)

Атрибут `[InternalBufferCapacity(0)]` на `FlowFieldCell` говорит ECS: «не пытайся впихнуть 576 клеток внутрь чанка сущности (там мало места), храни этот буфер сразу в отдельной неуправляемой памяти кучи».

---

### 3) `CheckBox` и `BoxCast` — как сетка узнаёт, где стены?
По методичке построение навигационной сетки состоит из **двух шагов**:

1. **`collisionWorld.CheckBox`** — «опускаем коробочку в центр клетки и спрашиваем: коснулись ли мы чего-нибудь?»
   - Проверяем слой стен (`Obstacle`): если коснулись → клетка **непроходима** (`Walkable = false`).
   - Проверяем слой болота (`SlowSurface`): если коснулись → клетка проходима, но **цена входа в неё в 2 раза дороже** (`CostMultiplier = 2`).
2. **`collisionWorld.BoxCast`** — «протаскиваем коробочку по воздуху из центра одной клетки в центр соседней клетки».
   - Зачем это нужно, если обе клетки сами по себе проходимы?
   - **Причина А:** между двумя клетками может стоять тонкая стена.
   - **Причина Б (очень важно!):** диагональные углы! Если клетка `(0,0)` и `(1,1)` свободны, но сбоку в `(1,0)` торчит стена, то при шаге по диагонали агент врезался бы плечом в угол стены. `BoxCast` с шириной агента зацепит этот угол и **запретит диагональный переход**!

---

### 4) Битовая маска (`byte AllowedNeighborsMask`)
У каждой клетки есть **8 соседей**:
- `0` — вверх `(0, +1)` (прямой, цена `10`)
- `1` — вправо `(+1, 0)` (прямой, цена `10`)
- `2` — вниз `(0, -1)` (прямой, цена `10`)
- `3` — влево `(-1, 0)` (прямой, цена `10`)
- `4` — вверх-вправо `(+1, +1)` (диагональ, цена `14`)
- `5` — вниз-вправо `(+1, -1)` (диагональ, цена `14`)
- `6` — вниз-влево `(-1, -1)` (диагональ, цена `14`)
- `7` — вверх-влево `(-1, +1)` (диагональ, цена `14`)

Почему цены именно **10** и **14**?
Если шаг по прямой = `1`, то диагональ квадрата по теореме Пифагора = $\sqrt{2} \approx 1.414$. Чтобы работать с быстрыми целыми числами (`int`), а не дробными (`float`), умножаем на 10 и получаем `10` и `14` (ровно как в методичке!).

Чтобы хранить 8 ответов «можно пройти / нельзя пройти» (да/нет), нам хватит **1 байта (`byte`)**, потому что в 1 байте ровно **8 бит** — по биту на каждое направление `0..7`!
- **`1 << dir`** — берём единицу и сдвигаем её на `dir` позиций влево.
  - `1 << 0` = `00000001` (бит 0)
  - `1 << 3` = `00001000` (бит 3)
- **`mask |= (byte)(1 << dir)`** — **включить** бит `dir` (записать «проход в сторону `dir` разрешён»).
- **`(mask & (1 << dir)) != 0`** — **проверить**, включён ли бит `dir` (если результат не ноль — проход разрешён).

---

### 5) Приоритетная очередь и бинарная куча (`NativeMinHeap`) — зачем они?

В методичке (шаги 2–3 алгоритма Flow Field) написано:
> «Добавляем целевую клетку в **приоритетную очередь**. Извлекаем из очереди клетку с **наименьшей стоимостью**».

**Почему нельзя взять обычную очередь (кто первый пришёл — тот первый вышел)?**
Потому что у нас разные цены шагов:
- шаг по прямой = `10`;
- шаг по диагонали = `14`;
- шаг через болото = `20` или `28`.

Если всегда доставать из очереди клетку с **самой маленькой накопленной ценой**, волна будет распространяться честно: в болоте она «замедляется», а по обычной земле успевает обойти болото вокруг, найдя более дешёвый путь! (Это классический алгоритм Дейкстры).

**Что такое куча (`NativeMinHeap`)?**
В C# внутри Burst нельзя использовать стандартную `PriorityQueue<T>` (это управляемый класс). Поэтому мы написали свою простую **бинарную минимальную кучу** на базе `NativeList<HeapNode>`.

Представь **пирамиду (дерево)**, где наверху (в индексе `0`) **ВСЕГДА лежит элемент с самой маленькой ценой `Cost`**, а любой родитель дешевле своих двух детей:

```text
         [0] Cost=0          <- корень (всегда минимум!)
        /          \
   [1] Cost=10    [2] Cost=14
    /       \
[3] Cost=20 [4] Cost=24
```

Эта пирамида хранится прямо в плоском массиве `items` без указателей:
- Для узла `parent`:
  - левый ребёнок = `parent * 2 + 1` (в коде `(parent << 1) + 1`, сдвиг влево на 1 — это быстрое умножение на 2);
  - правый ребёнок = `left + 1`.
- Для узла `child`:
  - его родитель = `(child - 1) / 2` (в коде `(child - 1) >> 1`, сдвиг вправо на 1 — это быстрое деление на 2).

У кучи ровно 2 операции:
1. **`Push(cellIndex, cost)`** — кладёт новый узел в самый конец массива и «всплывает» его вверх (меняет местами с родителем), пока он дешевле родителя.
2. **`PopMin()`** — забирает самый дешёвый элемент из корня `[0]`, на освободившееся место `[0]` ставит последний элемент массива, и «проталкивает» его вниз (меняет с самым дешёвым из двух детей), пока порядок пирамиды не восстановится.

Это работает молниеносно — за $O(\log N)$ шагов (для 576 клеток — максимум 9–10 сравнений!).

---

### 6) Что такое `IEnableableComponent`, `EnabledRefRW`, `ComponentLookup` и `ECB`?

1. **Обычный способ в ECS (`AddComponent` / `RemoveComponent`)** — медленный для частой смены состояний, потому что при добавлении/удалении компонента Unity **перекладывает сущность в другой кусок памяти (архетип)** (это называется *структурным изменением*).
2. **`IEnableableComponent`** — компонент **всегда лежит на сущности**, но рядом с ним в чанке есть 1 бит-выключатель (`true` / `false`).
   - Включить/выключить такой тег — это просто поменять 1 бит! Сущность никуда в памяти не переезжает, никаких `EntityCommandBuffer` для смены состояния не нужно.
   - Когда система в `Execute(...)` запрашивает `EnabledRefRW<UnitMoveToTargetState>`, ECS **автоматически отфильтровывает** и подаёт в систему **только тех агентов, у которых этот бит сейчас `true`**!
3. **`ComponentLookup<T>`** — это «справочник по ID сущности».
   - Зачем он нужен внутри `UnitMoveStateJob`?
   - `UnitMoveStateJob` выбрала только агентов с включённым `UnitMoveToTargetState`. Но чтобы переключить агента в отдых (`UnitRestState`), джобе нужно дотянуться до **выключенного** компонента `UnitRestState` на этой же сущности!
   - Через `RestStateLookup.GetEnabledRefRW<UnitRestState>(entity)` мы получаем доступ к выключателю нужного состояния и передаём оба выключателя в `StateMachineUtility.SwitchState(moveState, restState)`.
4. **`BufferLookup<FlowFieldCell>`** — такой же «справочник», только для `DynamicBuffer`. С его помощью джоба агента открывает буфер клеток `GridCellsLookup[GridEntity]` по ID сущности-сетки.
5. **`EntityCommandBuffer` (`ECB`)** — «блокнот отложенных команд» для создания/удаления сущностей (`Instantiate`, `SetComponent`). Сначала записываем команды в блокнот, а в конце кадра вызываем `ecb.Playback(state.EntityManager)`, чтобы применить их разом. Используется у нас только при спавне новых агентов по кнопке.

---

## 1.4. Как работает наша State Machine (Машина состояний)

У каждого агента есть **ровно 3 включаемых тега**, и в любой момент времени включён **строго один**:

```text
           стамина <= 0.01
  [Бег] ────────────────────► [Отдых]
  (Move) ◄──────────────────── (Rest)
    │ ▲    стамина >= 50%        │
    │ │                          │ цель перенесли
    │ │ цель ушла                │ прямо к агенту
    │ │ (> StoppingDistance)     │
    ▼ │                          ▼
  [Атака] ◄──────────────────────┘
  (Attack)
```

И под каждое состояние написана **своя отдельная ECS-система** (как требует методичка):
- `UnitMoveStateSystem` — работает только с теми, у кого включён `UnitMoveToTargetState`.
- `UnitRestStateSystem` — работает только с теми, у кого включён `UnitRestState`.
- `UnitAttackStateSystem` — работает только с теми, у кого включён `UnitAttackState`.

Никакого `switch (currentState)` и никаких гигантских `if/else` на 200 строк!

---

## 1.5. Что происходит в каждом кадре игры (порядок систем)

Внутри `SimulationSystemGroup` (после того как физика `FixedStepSimulationSystemGroup` обновила `CollisionWorld`) системы запускаются строго в таком порядке (задано атрибутами `[UpdateBefore]` / `[UpdateAfter]`):

1. **`Practice6CommandSystem`** — проверяет, нажал ли пользователь в UI «Переместить цель» (двигает куб цели) или «Добавить агентов» (спавнит новых агентов).
2. **`FlowFieldBuildSystem`** —
   - на 1-м кадре строит карту стен и переходов (`CheckBox` + `BoxCast`);
   - если поле ещё не считалось ИЛИ цель переехала в другую клетку — заново запускает `CalculateFlowField` от новой клетки цели;
   - в остальные кадры просто проверяет 1 `if` и сразу выходит (0 лишней нагрузки!).
3. **`UnitMoveStateSystem`** — двигает всех агентов в состоянии «Бег» вдоль стрелок Flow Field, тратит стамину, при необходимости переключает в «Отдых» или «Атаку».
4. **`UnitRestStateSystem`** — восстанавливает стамину всем агентам в состоянии «Отдых», при достижении 50% возвращает в «Бег».
5. **`UnitAttackStateSystem`** — поворачивает агентов в состоянии «Атака» к цели, тикает удары, а если цель переместили далеко — возвращает их в «Бег».
6. **`Practice6UI.OnGUI()`** (на главном потоке) — рисует кнопки, читает `IsComponentEnabled` для подписей над шариками и рисует стрелки на полу.

---

# ЧАСТЬ 2. ПОСТРОЧНЫЙ РАЗБОР ВСЕХ 9 СКРИПТОВ

Идём в лучшем порядке для понимания: сначала **данные**, потом **запекание**, потом два главных «мозга» (**FlowFieldBuildSystem** и **Practice6StateSystems**), и в конце **команды и UI**.

---

## 2.1. `Practice6Components.cs` (все данные и утилита стейт-машины)

В этом файле нет систем — только описания структур данных и маленькая утилита `SwitchState`.

### Блок 1: слои физики и теги-метки (строки 1–18)
```csharp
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
```
**Разбор:**
- `Pr6Layers` — битовые константы слоёв для `Unity.Physics`. Почему сдвиги `<< 4`, `<< 5`, `<< 6` (числа 16, 32, 64)? Потому что биты `0..3` (1, 2, 4, 8) уже заняты в 4-й практике (`Pr4_Layers`). Так слои разных практик гарантированно не пересекаются.
  - `Obstacle` — слой непроходимых стен.
  - `SlowSurface` — слой замедляющего болота.
  - `NavQuery` — слой, от имени которого `CheckBox` и `BoxCast` делают запросы.
- Четыре пустых `struct` с `: IComponentData` — это **компоненты-теги** (занимают 0 байт памяти, нужны как ярлычки):
  - `Practice6Config` — вешается на объект сетки; все системы 6-й практики имеют `RequireForUpdate<Practice6Config>()`, чтобы вообще не включаться в сценах 1–5 практик.
  - `Pr6TargetTag` — ярлык на красном кубе цели (свой, а не `TargetTag` из 1-й практики, чтобы старая `MoveToTargetSystem` не мешала).
  - `Pr6ObstacleTag` — ярлык на стенах и болоте.
  - `Pr6UnitTag` — ярлык на шариках-агентах.

### Блок 2: сетка Flow Field и одна клетка (строки 20–39)
```csharp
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
```
**Разбор:**
- `FlowFieldGridData` — «паспорт» навигационной сетки:
  - `Origin` — мировые `(x, z)` левого нижнего угла карты (`-12, -12`).
  - `Width`, `Height` — размер сетки в клетках (`24 × 24`).
  - `CellSize` — сторона одной клетки (`1.0` метра).
  - `LastTargetCell` — координаты клетки, в которой стояла цель при прошлом расчёте. Нужны, чтобы не пересчитывать Flow Field каждый кадр впустую.
  - `IsTopologyBuilt` — `true`, когда стены и переходы уже проверены через `CheckBox`/`BoxCast` (делается 1 раз при старте).
  - `IsFieldBuilt` — `true`, когда стоимости и стрелки рассчитаны хотя бы 1 раз.
  - `BuildCount` — счётчик, сколько раз строилось поле (для теста и отладки).
- `FlowFieldCell : IBufferElementData` — данные **одной клетки** в буфере:
  - `Walkable` — можно ли вообще стоять в этой клетке (`false`, если там стена).
  - `AllowedNeighborsMask` — 8-битная маска: в какие из 8 соседних клеток разрешён шаг без столкновения со стеной.
  - `CostMultiplier` — множитель цены входа: `1` для обычного пола, `2` для болота.
  - `BestCost` — минимальная найденная цена пути от этой клетки до цели (`0` в цели, `int.MaxValue` если недостижима).
  - `Direction` — готовый единичный вектор `(x, z)`, куда идти агенту из этой клетки.

### Блок 3: команды UI и параметры агента (строки 41–70)
```csharp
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
```
**Разбор:**
- `Practice6Commands` — «почтовый ящик» между UI и ECS (как в 5-й практике):
  - `SpawnRequests` — сколько новых агентов запрошено кнопкой спавна.
  - `CycleTargetPosition` — флаг `true`, если нажали «Переместить цель».
  - `TargetPresetIndex` — номер текущей угловой позиции цели (`0..3`).
  - `UnitPrefab` — ссылка на запечённую сущность-шаблон агента.
  - `Random` — генератор случайных чисел DOTS (`Unity.Mathematics.Random`).
  - `TotalAttackHits` — общий счётчик ударов по цели.
- `Pr6MovementData` — базовая скорость `Speed` и радиус перехода в атаку `StoppingDistance`.
- `Pr6StaminaData` — текущая/максимальная выносливость, скорость траты (`DrainRate`) и восстановления (`RecoveryRate`).
- `Pr6AttackData` — период удара (`AttackInterval`), таймер до следующего удара (`Timer`) и число ударов этого агента (`HitsDone`).

### Блок 4: Enableable-теги состояний и `StateMachineUtility` (строки 72–91)
```csharp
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
```
**Разбор (1-в-1 со стр. 6–7 методички):**
- `IStateTag` — пустой маркерный интерфейс. Нужен только для ограничения (`where TFrom : ..., IStateTag`), чтобы в `SwitchState` случайно нельзя было передать обычный компонент, не являющийся состоянием.
- `UnitMoveToTargetState`, `UnitRestState`, `UnitAttackState` — три пустые структуры, реализующие **`IEnableableComponent`** (то есть их можно включать и выключать битом без удаления с сущности).
- `SwitchState<TFrom, TTo>` — удобный Burst-метод: принимает изменяемые ссылки на биты старого и нового состояния (`EnabledRefRW`), **выключает** `fromTag` (`false`) и **включает** `toTag` (`true`).

---

## 2.2. Четыре Authoring-скрипта (запекание GameObject → Entity)

В Unity DOTS сцена `SubScene` редактируется обычными `GameObject`, а при сборке (Baking) специальные классы `Baker<T>` превращают их в `Entity` с нужными компонентами.

### А) `Practice6UnitAuthoring.cs` (шарик-агент)
```csharp
public class Practice6UnitAuthoring : MonoBehaviour
{
    public float speed = 4.5f;
    public float stoppingDistance = 1.3f;
    public float maxStamina = 20f;
    public float staminaDrainRate = 8f;
    public float staminaRecoveryRate = 10f;
    public float attackInterval = 0.7f;

    class UnitBaker : Baker<Practice6UnitAuthoring>
    {
        public override void Bake(Practice6UnitAuthoring authoring)
        {
            Entity entity = GetEntity(TransformUsageFlags.Dynamic);
            AddComponent<Pr6UnitTag>(entity);
            AddComponent(entity, new Pr6MovementData
            {
                Speed = math.max(0.1f, authoring.speed),
                StoppingDistance = math.max(0.2f, authoring.stoppingDistance)
            });
            AddComponent(entity, new Pr6StaminaData
            {
                Current = math.max(1f, authoring.maxStamina),
                Max = math.max(1f, authoring.maxStamina),
                DrainRate = math.max(0.1f, authoring.staminaDrainRate),
                RecoveryRate = math.max(0.1f, authoring.staminaRecoveryRate)
            });
            AddComponent(entity, new Pr6AttackData
            {
                AttackInterval = math.max(0.1f, authoring.attackInterval),
                Timer = 0f,
                HitsDone = 0
            });
            // добавляем все 3 тега состояний и включаем только первый
            AddComponent(entity, new UnitMoveToTargetState());
            AddComponent(entity, new UnitRestState());
            AddComponent(entity, new UnitAttackState());
            SetComponentEnabled<UnitMoveToTargetState>(entity, true);
            SetComponentEnabled<UnitRestState>(entity, false);
            SetComponentEnabled<UnitAttackState>(entity, false);
        }
    }
}
```
**Разбор:**
- `GetEntity(TransformUsageFlags.Dynamic)` — создаёт сущность с компонентом `LocalTransform`, потому что агент будет двигаться.
- `math.max(...)` — защита от случайных нулей или отрицательных чисел в инспекторе.
- Самые важные 6 строчек внизу: **вешаем все 3 состояния сразу**, но через `SetComponentEnabled` оставляем включённым **только `UnitMoveToTargetState`**, а `UnitRestState` и `UnitAttackState` выключаем (`false`). Это «стартовое состояние» стейт-машины (прямо как на скриншоте стр. 6 шпаргалки).

---

### Б) `Practice6GridAuthoring.cs` (конфигурация сетки и команд)
```csharp
public class Practice6GridAuthoring : MonoBehaviour
{
    public Vector2 origin = new Vector2(-12f, -12f);
    public int width = 24;
    public int height = 24;
    public float cellSize = 1f;
    public GameObject unitPrefab;
    public uint seed = 2026u;

    class GridBaker : Baker<Practice6GridAuthoring>
    {
        public override void Bake(Practice6GridAuthoring authoring)
        {
            Entity entity = GetEntity(TransformUsageFlags.None);
            AddComponent<Practice6Config>(entity);
            AddComponent(entity, PhysicsStep.Default);
            int safeWidth = math.max(1, authoring.width);
            int safeHeight = math.max(1, authoring.height);
            AddComponent(entity, new FlowFieldGridData
            {
                Origin = new float2(authoring.origin.x, authoring.origin.y),
                Width = safeWidth,
                Height = safeHeight,
                CellSize = math.max(0.25f, authoring.cellSize),
                LastTargetCell = new int2(-1, -1),
                IsTopologyBuilt = false,
                IsFieldBuilt = false,
                BuildCount = 0
            });
            var buffer = AddBuffer<FlowFieldCell>(entity);
            int totalCells = safeWidth * safeHeight;
            buffer.ResizeUninitialized(totalCells);
            for (int i = 0; i < totalCells; i++)
            {
                buffer[i] = new FlowFieldCell
                {
                    Walkable = true,
                    AllowedNeighborsMask = 0,
                    CostMultiplier = 1,
                    BestCost = int.MaxValue,
                    Direction = float2.zero
                };
            }
            Entity prefabEntity = authoring.unitPrefab != null
                ? GetEntity(authoring.unitPrefab, TransformUsageFlags.Dynamic)
                : Entity.Null;
            AddComponent(entity, new Practice6Commands
            {
                UnitPrefab = prefabEntity,
                Random = new Unity.Mathematics.Random(authoring.seed == 0u ? 1u : authoring.seed)
            });
        }
    }
}
```
**Разбор:**
- `TransformUsageFlags.None` — самой сетке не нужен `LocalTransform`, она просто хранит данные.
- `AddComponent<Practice6Config>` — «рубильник», включающий все системы 6-й практики.
- `PhysicsStep.Default` — запускает физический мир `Unity.Physics`, чтобы в нём появились коллайдеры стен.
- `LastTargetCell = new int2(-1, -1)` — заведомо невозможная координата клетки, чтобы на первом же кадре система поняла: «цель не совпадает с прошлым расчётом, пора считать Flow Field».
- `AddBuffer<FlowFieldCell>(entity)` + `ResizeUninitialized(576)` — выделяет буфер на 576 клеток и заполняет стартовыми значениями (`BestCost = int.MaxValue`).
- `GetEntity(authoring.unitPrefab, TransformUsageFlags.Dynamic)` — запекает GameObject-префаб шарика в Entity-префаб и кладёт его ссылку в `Practice6Commands.UnitPrefab`.
- `seed == 0u ? 1u : authoring.seed` — у `Unity.Mathematics.Random` нулевое зерно запрещено (вызовет ошибку), поэтому страхуемся единицей.

---

### В) `Practice6ObstacleAuthoring.cs` (стены и болото)
```csharp
public class Practice6ObstacleAuthoring : MonoBehaviour
{
    public enum SurfaceKind { WallObstacle, SwampSlowSurface }
    public SurfaceKind kind = SurfaceKind.WallObstacle;
    public Vector3 boxSize = Vector3.one;

    class ObstacleBaker : Baker<Practice6ObstacleAuthoring>
    {
        public override void Bake(Practice6ObstacleAuthoring authoring)
        {
            Entity entity = GetEntity(TransformUsageFlags.Renderable);
            AddComponent<Pr6ObstacleTag>(entity);
            bool isWall = authoring.kind == SurfaceKind.WallObstacle;
            var filter = new CollisionFilter
            {
                BelongsTo = isWall ? Pr6Layers.Obstacle : Pr6Layers.SlowSurface,
                CollidesWith = Pr6Layers.NavQuery,
                GroupIndex = 0
            };
            var material = Unity.Physics.Material.Default;
            material.CollisionResponse = isWall
                ? CollisionResponsePolicy.Collide
                : CollisionResponsePolicy.RaiseTriggerEvents;
            var collider = Unity.Physics.BoxCollider.Create(new BoxGeometry
            {
                Center = float3.zero,
                Size = math.max(new float3(0.05f), (float3)authoring.boxSize),
                Orientation = quaternion.identity,
                BevelRadius = 0f
            }, filter, material);
            AddBlobAsset(ref collider, out _);
            AddComponent(entity, new PhysicsCollider { Value = collider });
            AddSharedComponent(entity, new PhysicsWorldIndex { Value = 0 });
        }
    }
}
```
**Разбор:**
- `TransformUsageFlags.Renderable` — стена не двигается, ей достаточно статического положения.
- `CollisionFilter`:
  - `BelongsTo` — кто этот объект (`Obstacle` для стены, `SlowSurface` для болота).
  - `CollidesWith = Pr6Layers.NavQuery` — объект будет реагировать на `CheckBox`/`BoxCast` при построении сетки.
- `BoxCollider.Create(...)` — создаёт неуправляемый физический коллайдер-коробку размером `boxSize` в Blob-памяти (особая постоянная память DOTS).
- `AddBlobAsset(ref collider, out _)` — регистрирует этот Blob в системе запекания, чтобы Unity сама его потом освободила без утечек памяти.
- `PhysicsWorldIndex { Value = 0 }` — помещает коллайдер в основной физический мир, из которого потом берётся `CollisionWorld`.

---

### Г) `Practice6TargetAuthoring.cs` (красный куб цели)
```csharp
public class Practice6TargetAuthoring : MonoBehaviour
{
    class TargetBaker : Baker<Practice6TargetAuthoring>
    {
        public override void Bake(Practice6TargetAuthoring authoring)
        {
            Entity entity = GetEntity(TransformUsageFlags.Dynamic);
            AddComponent<Pr6TargetTag>(entity);
        }
    }
}
```
**Разбор:**
- Самый короткий скрипт: делает куб цели подвижной сущностью (`Dynamic`, чтобы мы могли телепортировать его кнопкой) и вешает на него метку `Pr6TargetTag`.

---
## 2.3. `FlowFieldBuildSystem.cs` (ПОДРОБНЫЙ РАЗБОР ПОИСКА ПУТИ)

Это главный скрипт **1-й части задания**. Он состоит из трёх больших кусков:
1. `FlowFieldGridHelper` — математические функции-переводчики (координаты мира ↔ номера клеток).
2. `FlowFieldBuildSystem` — сама ECS-система (`OnCreate`, `OnUpdate`, `BuildGridTopology`, `FindNearestWalkableCell`, `CalculateFlowField`, `SmoothDirections`).
3. `NativeMinHeap` — приоритетная очередь на бинарной минимальной куче.

Разбираем абсолютно всё сверху вниз.

---

### Блок 1: `FlowFieldGridHelper` — таблица соседей и цен (строки 8–50)
```csharp
// вспомогательные константы и функции перевода мировых координат в индексы навигационной сетки
public static class FlowFieldGridHelper
{
    // цена перехода по прямой между соседними клетками равна 10 как предложено в методичке
    public const int StraightCost = 10;
    // цена перехода по диагонали равна 14 что приближает корень из двух в целых числах
    public const int DiagonalCost = 14;

    // возвращает смещение к одному из 8 соседей первые 4 по прямой и следующие 4 по диагонали
    public static int2 GetNeighborOffset(int dirIndex)
    {
        switch (dirIndex)
        {
            case 0: return new int2(0, 1);
            case 1: return new int2(1, 0);
            case 2: return new int2(0, -1);
            case 3: return new int2(-1, 0);
            case 4: return new int2(1, 1);
            case 5: return new int2(1, -1);
            case 6: return new int2(-1, -1);
            default: return new int2(-1, 1);
        }
    }

    // возвращает индекс противоположного направления чтобы проверить разрешен ли переход от соседа к текущей клетке
    public static int GetOppositeDirection(int dirIndex)
    {
        switch (dirIndex)
        {
            case 0: return 2;
            case 1: return 3;
            case 2: return 0;
            case 3: return 1;
            case 4: return 6;
            case 5: return 7;
            case 6: return 4;
            default: return 5;
        }
    }

    // возвращает базовую стоимость шага 10 для первых четырех прямых направлений и 14 для четырех диагональных
    public static int GetStepBaseCost(int dirIndex) => dirIndex < 4 ? StraightCost : DiagonalCost;
```
**Разбор:**
- `StraightCost = 10`, `DiagonalCost = 14` — цены шагов из методички (целые числа вместо `1.0` и `1.414`).
- `GetNeighborOffset(dirIndex)` — по номеру направления `0..7` выдаёт смещение `(dx, dz)`:
  - `0..3`: север `(0,1)`, восток `(1,0)`, юг `(0,-1)`, запад `(-1,0)`.
  - `4..7`: СВ `(1,1)`, ЮВ `(1,-1)`, ЮЗ `(-1,-1)`, СЗ `(-1,1)`.
- `GetOppositeDirection(dirIndex)` — разворачивает направление на 180° (север `0` ↔ юг `2`, СВ `4` ↔ ЮЗ `6`). Зачем это нужно? Потому что при волновом обходе от цели мы смотрим **от текущей клетки `A` к соседу `B`**, но агент пойдёт **наоборот — из `B` в `A`**! Значит, проверять нужно, разрешён ли переход именно **из `B` в `A`** (противоположное направление).
- `GetStepBaseCost(dirIndex)` — если индекс `0..3`, отдаёт `10`, если `4..7`, отдаёт `14`.

---

### Блок 2: `FlowFieldGridHelper` — перевод координат мира ↔ сетка (строки 51–75)
```csharp
    // переводит мировую позицию на плоскости xz в целочисленные координаты клетки сетки
    public static int2 WorldToCell(float3 worldPos, in FlowFieldGridData grid)
    {
        int x = (int)math.floor((worldPos.x - grid.Origin.x) / grid.CellSize);
        int z = (int)math.floor((worldPos.z - grid.Origin.y) / grid.CellSize);
        return new int2(x, z);
    }

    // вычисляет мировой центр указанной клетки на заданной высоте y
    public static float3 CellToWorldCenter(int2 cell, in FlowFieldGridData grid, float y = 0f)
    {
        float worldX = grid.Origin.x + (cell.x + 0.5f) * grid.CellSize;
        float worldZ = grid.Origin.y + (cell.y + 0.5f) * grid.CellSize;
        return new float3(worldX, y, worldZ);
    }

    // проверяет лежит ли пара координат клетки внутри границ навигационной сетки
    public static bool IsInsideGrid(int2 cell, in FlowFieldGridData grid)
    {
        return cell.x >= 0 && cell.x < grid.Width && cell.y >= 0 && cell.y < grid.Height;
    }

    // сворачивает двумерные координаты клетки в линейный индекс буфера flowfieldcell
    public static int ToFlatIndex(int2 cell, int width) => cell.y * width + cell.x;
}
```
**Разбор:**
- `WorldToCell`: допустим, сетка начинается в `Origin = (-12, -12)`, `CellSize = 1`. Агент стоит в точке `x = -11.3, z = -10.8`.
  - `(-11.3 - (-12)) / 1 = 0.7` → `math.floor(0.7)` (округление вниз) = `0`.
  - `(-10.8 - (-12)) / 1 = 1.2` → `math.floor(1.2)` = `1`.
  - Агент в клетке `(0, 1)`.
  - Обрати внимание: у `float2 Origin` поля называются `.x` и `.y`, хотя `.y` хранит мировую координату `Z` (плоскость пола `XZ`).
- `CellToWorldCenter`: обратная формула. Почему `+ 0.5f`? Потому что клетка `(0, 0)` занимает отрезок от `-12` до `-11`, а её **центр** находится ровно посередине: `-12 + 0.5 = -11.5`.
- `IsInsideGrid`: проверяет, не вышли ли мы за границы `[0..23, 0..23]`, чтобы не поймать выход за пределы буфера.
- `ToFlatIndex`: переводит `(x, z)` в номер элемента в `DynamicBuffer<FlowFieldCell>` (`cell.y * width + cell.x`).

---

### Блок 3: Заголовок системы `FlowFieldBuildSystem`, `OnCreate` и `OnUpdate` (строки 77–148)
```csharp
// система строит навигационную сетку через checkbox и boxcast и рассчитывает общее поле направлений flow field
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(FixedStepSimulationSystemGroup))]
public partial struct FlowFieldBuildSystem : ISystem
{
    // запрос подсчитывает сколько препятствий и поверхностей должно быть проиндексировано в collisionworld
    EntityQuery obstacleQuery;

    public void OnCreate(ref SystemState state)
    {
        // система работает только в сцене шестой практики где есть метка practice6config
        state.RequireForUpdate<Practice6Config>();
        // для проверки препятствий требуется готовый физический мир unity physics
        state.RequireForUpdate<PhysicsWorldSingleton>();
        // для расчета поля направлений нужна общая цель
        state.RequireForUpdate<Pr6TargetTag>();
        // кешируем запрос статических объектов разметки сетки
        obstacleQuery = state.GetEntityQuery(ComponentType.ReadOnly<Pr6ObstacleTag>());
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        // получаем сущность с параметрами навигационной сетки и ее динамический буфер клеток
        Entity gridEntity = SystemAPI.GetSingletonEntity<FlowFieldGridData>();
        var gridRW = SystemAPI.GetComponentRW<FlowFieldGridData>(gridEntity);
        DynamicBuffer<FlowFieldCell> cells = SystemAPI.GetBuffer<FlowFieldCell>(gridEntity);

        // берем актуальный collisionworld построенный физическим циклом
        CollisionWorld collisionWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>().CollisionWorld;
        int expectedObstacles = obstacleQuery.CalculateEntityCount();

        // если физический мир еще не успел проиндексировать коллайдеры стен на старте сцены ждем следующий кадр
        if (!gridRW.ValueRO.IsTopologyBuilt && expectedObstacles > 0 && collisionWorld.NumBodies < expectedObstacles)
        {
            return;
        }

        // один раз сканируем проходимость клеток через checkbox и переходы между соседями через boxcast
        if (!gridRW.ValueRO.IsTopologyBuilt)
        {
            BuildGridTopology(in collisionWorld, in gridRW.ValueRO, ref cells);
            gridRW.ValueRW.IsTopologyBuilt = true;
        }

        // читаем текущую мировую позицию общей цели к которой стремятся все агенты
        Entity targetEntity = SystemAPI.GetSingletonEntity<Pr6TargetTag>();
        float3 targetPos = SystemAPI.GetComponent<LocalTransform>(targetEntity).Position;

        // переводим координаты цели в клетку сетки и ограничиваем ее границами поля
        int2 rawTargetCell = FlowFieldGridHelper.WorldToCell(targetPos, in gridRW.ValueRO);
        int2 clampedTargetCell = math.clamp(
            rawTargetCell,
            new int2(0, 0),
            new int2(gridRW.ValueRO.Width - 1, gridRW.ValueRO.Height - 1));

        // если цель случайно оказалась внутри стены выбираем ближайшую проходимую клетку вокруг нее
        int2 resolvedTargetCell = FindNearestWalkableCell(clampedTargetCell, in gridRW.ValueRO, in cells);

        // если поле уже построено для этой же клетки цели то повторный пересчет не требуется
        if (gridRW.ValueRO.IsFieldBuilt && math.all(resolvedTargetCell == gridRW.ValueRO.LastTargetCell))
        {
            return;
        }

        // запускаем волновой расчет стоимостей и направлений flow field от целевой клетки ко всем остальным
        CalculateFlowField(resolvedTargetCell, in gridRW.ValueRO, ref cells);
        gridRW.ValueRW.LastTargetCell = resolvedTargetCell;
        gridRW.ValueRW.IsFieldBuilt = true;
        gridRW.ValueRW.BuildCount++;
    }
```
**Разбор:**
- `[UpdateAfter(typeof(FixedStepSimulationSystemGroup))]` — гарантирует, что система запускается **после** физического цикла, когда `CollisionWorld` уже собран.
- `OnCreate`:
  - три `RequireForUpdate` — система спит, пока не загрузятся `Practice6Config`, `PhysicsWorldSingleton` и `Pr6TargetTag`;
  - `obstacleQuery` — закешированный запрос, считающий, сколько сущностей с `Pr6ObstacleTag` (стен + болот) есть в сцене (у нас 4).
- `OnUpdate`:
  1. Берём `gridEntity` (сущность сетки), изменяемую ссылку `gridRW` (`ValueRO` — читать, `ValueRW` — писать) и буфер `cells` на 576 клеток.
  2. **Важная защита на строках 111–114:** на самом первом кадре `SubScene` может прогрузиться раньше, чем физика успеет добавить тела стен в `CollisionWorld` (`NumBodies == 0`). Если `NumBodies < expectedObstacles`, мы делаем `return;` и ждём следующий кадр, иначе сетка построилась бы «пустой без стен»!
  3. Если топология ещё не строилась (`!IsTopologyBuilt`), **один раз** вызываем `BuildGridTopology` и ставим `IsTopologyBuilt = true`. Больше `CheckBox`/`BoxCast` никогда не вызываются — экономим процессор!
  4. Берём позицию цели (`Pr6TargetTag`), переводим в клетку (`WorldToCell`), зажимаем в границы `0..23` (`math.clamp`), и на всякий случай страхуемся от попадания цели в стену (`FindNearestWalkableCell`).
  5. **Проверка кэша (строка 138):** `if (IsFieldBuilt && math.all(resolvedTargetCell == LastTargetCell)) return;` — если цель стоит в той же клетке, что и кадр назад, **сразу выходим!**
  6. Если цель сдвинулась (или это первый расчёт) — вызываем `CalculateFlowField`, запоминаем `LastTargetCell`, ставим `IsFieldBuilt = true` и увеличиваем `BuildCount++`.

---

### Блок 4: `BuildGridTopology` — проход 1 (`CheckBox`, строки 150–196)
```csharp
    // размечает проходимость клеток и допустимые переходы между соседями по методичке
    static void BuildGridTopology(in CollisionWorld collisionWorld, in FlowFieldGridData grid, ref DynamicBuffer<FlowFieldCell> cells)
    {
        // фильтр запросов которые ищут твердые непроходимые стены
        var wallFilter = new CollisionFilter
        {
            BelongsTo = Pr6Layers.NavQuery,
            CollidesWith = Pr6Layers.Obstacle,
            GroupIndex = 0
        };
        // фильтр запросов которые определяют клетки неудобной поверхности болота с повышенной ценой входа
        var swampFilter = new CollisionFilter
        {
            BelongsTo = Pr6Layers.NavQuery,
            CollidesWith = Pr6Layers.SlowSurface,
            GroupIndex = 0
        };

        // полуразмер проверочной коробки для самой клетки чуть меньше половины шага сетки чтобы не цеплять соседние клетки
        float halfCheck = grid.CellSize * 0.45f;
        float3 cellBoxHalfExtents = new float3(halfCheck, 0.4f, halfCheck);

        // сначала для каждой клетки проверяем не занята ли она стеной через collisionworld checkbox
        for (int z = 0; z < grid.Height; z++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int2 coord = new int2(x, z);
                int idx = FlowFieldGridHelper.ToFlatIndex(coord, grid.Width);
                // поднимаем центр проверки на уровень стен над полом
                float3 center = FlowFieldGridHelper.CellToWorldCenter(coord, in grid, 0.6f);

                // если checkbox пересек стену клетка помечается непроходимой
                bool blockedByWall = collisionWorld.CheckBox(center, quaternion.identity, cellBoxHalfExtents, wallFilter);
                // если checkbox пересек зону болота цена входа в такую клетку увеличивается в 2 раза как в примере из методички
                bool inSwamp = !blockedByWall && collisionWorld.CheckBox(center, quaternion.identity, cellBoxHalfExtents, swampFilter);

                cells[idx] = new FlowFieldCell
                {
                    Walkable = !blockedByWall,
                    AllowedNeighborsMask = 0,
                    CostMultiplier = (byte)(inSwamp ? 2 : 1),
                    BestCost = int.MaxValue,
                    Direction = float2.zero
                };
            }
        }
```
**Разбор:**
- Создаём два фильтра (`wallFilter` ищут только стены `Obstacle`, `swampFilter` ищут только болото `SlowSurface`).
- `halfCheck = 0.45f`: полная ширина проверочной коробки `0.9 × 0.9` внутри клетки `1.0 × 1.0`. Зачем `0.45`, а не `0.5`? Чтобы из-за погрешности `float` коробка не зацепила стену, стоящую строго в *соседней* клетке!
- Пробегаем двойным циклом все `24 × 24 = 576` клеток.
- Центр проверки берём на высоте `y = 0.6f` (пол на `y = 0`, стены от `0` до `2`, болото от `0` до `1` — значит на высоте `0.6` мы точно попадём и в стены, и в болото).
- `CheckBox` возвращает `bool`: `true`, если коробка пересекла хоть один коллайдер нужного слоя.
- Записываем в `cells[idx]`: `Walkable = !blockedByWall` и `CostMultiplier = 2` (для болота) или `1` (для земли).

---

### Блок 5: `BuildGridTopology` — проход 2 (`BoxCast`, строки 198–250)
```csharp
        // полуразмер коробки для boxcast учитывает габарит агента и не позволяет срезать диагональные углы стен
        float castHalf = grid.CellSize * 0.35f;
        float3 castHalfExtents = new float3(castHalf, 0.35f, castHalf);

        // затем для каждой проходимой клетки проверяем все 8 соседних переходов с помощью collisionworld boxcast
        for (int z = 0; z < grid.Height; z++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int2 current = new int2(x, z);
                int currentIdx = FlowFieldGridHelper.ToFlatIndex(current, grid.Width);
                FlowFieldCell cellData = cells[currentIdx];
                if (!cellData.Walkable) continue;

                float3 fromCenter = FlowFieldGridHelper.CellToWorldCenter(current, in grid, 0.6f);
                byte mask = 0;

                for (int dir = 0; dir < 8; dir++)
                {
                    int2 neighbor = current + FlowFieldGridHelper.GetNeighborOffset(dir);
                    // пропускаем соседей за пределами сетки
                    if (!FlowFieldGridHelper.IsInsideGrid(neighbor, in grid)) continue;

                    int neighborIdx = FlowFieldGridHelper.ToFlatIndex(neighbor, grid.Width);
                    // переход невозможен если соседняя клетка сама по себе непроходима
                    if (!cells[neighborIdx].Walkable) continue;

                    float3 toCenter = FlowFieldGridHelper.CellToWorldCenter(neighbor, in grid, 0.6f);
                    float3 delta = toCenter - fromCenter;
                    float distance = math.length(delta);
                    float3 castDir = delta / distance;

                    // проверяем через boxcast нет ли между двумя проходимыми клетками тонкой перегородки или угла стены
                    bool hitWallBetween = collisionWorld.BoxCast(
                        fromCenter,
                        quaternion.identity,
                        castHalfExtents,
                        castDir,
                        distance,
                        wallFilter);

                    // если путь чист выставляем соответствующий бит в маске разрешенных переходов клетки
                    if (!hitWallBetween)
                    {
                        mask |= (byte)(1 << dir);
                    }
                }

                cellData.AllowedNeighborsMask = mask;
                cells[currentIdx] = cellData;
            }
        }
    }
```
**Разбор:**
- Пробегаем все **проходимые** клетки (`if (!cellData.Walkable) continue`).
- Для каждой клетки перебираем 8 соседей (`dir = 0..7`):
  - Если сосед за краем карты или сам непроходим — пропускаем.
  - Считаем вектор `delta = toCenter - fromCenter`, длину `distance` (`1.0` для прямого шага, `1.414` для диагонали) и единичное направление `castDir = delta / distance`.
  - Пускаем **`collisionWorld.BoxCast`** коробкой с полушириной `0.35` (полная ширина `0.7`, почти как диаметр нашего шарика `0.8`) от `fromCenter` на дистанцию `distance`.
  - Если `BoxCast` ничего не задел (`!hitWallBetween`), включаем бит `dir` в байте `mask`: `mask |= (byte)(1 << dir);`.
- Сохраняем готовую битовую маску обратно в `cells[currentIdx]`.
  *(Важно: в C# структуры копируются по значению! Если изменить `cellData`, но не сделать `cells[currentIdx] = cellData;`, изменение пропадёт!)*

---

### Блок 6: `FindNearestWalkableCell` (строки 252–276)
```csharp
    // находит ближайшую проходимую клетку если цель поставили прямо на препятствие
    static int2 FindNearestWalkableCell(int2 startCell, in FlowFieldGridData grid, in DynamicBuffer<FlowFieldCell> cells)
    {
        int startIdx = FlowFieldGridHelper.ToFlatIndex(startCell, grid.Width);
        if (cells[startIdx].Walkable) return startCell;

        int2 best = startCell;
        int bestDistSq = int.MaxValue;
        for (int z = 0; z < grid.Height; z++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int2 candidate = new int2(x, z);
                if (!cells[FlowFieldGridHelper.ToFlatIndex(candidate, grid.Width)].Walkable) continue;
                int2 diff = candidate - startCell;
                int distSq = diff.x * diff.x + diff.y * diff.y;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    best = candidate;
                }
            }
        }
        return best;
    }
```
**Разбор:**
- Защитная функция: если клетка цели проходима (`cells[startIdx].Walkable`), сразу возвращает её за 1 проверку.
- Если кто-то в редакторе задвинул красный куб внутрь стены, перебирает все проходимые клетки и возвращает ближайшую (считая квадрат расстояния `dx² + dz²` без лишнего квадратного корня).

---

### Блок 7: `CalculateFlowField` — само сердце алгоритма (строки 278–352)
```csharp
    // реализует шаги 1-7 алгоритма расчета flow field из методички с использованием приоритетной очереди
    static void CalculateFlowField(int2 targetCell, in FlowFieldGridData grid, ref DynamicBuffer<FlowFieldCell> cells)
    {
        int total = grid.Width * grid.Height;

        // шаг 1 у всех клеток сбрасываем стоимость в большое число int maxvalue и обнуляем вектор направления
        for (int i = 0; i < total; i++)
        {
            FlowFieldCell c = cells[i];
            c.BestCost = int.MaxValue;
            c.Direction = float2.zero;
            cells[i] = c;
        }

        int targetIdx = FlowFieldGridHelper.ToFlatIndex(targetCell, grid.Width);
        if (!cells[targetIdx].Walkable) return;

        // целевой клетке устанавливаем стоимость 0 так как агент в ней уже достиг пункта назначения
        FlowFieldCell targetData = cells[targetIdx];
        targetData.BestCost = 0;
        cells[targetIdx] = targetData;

        // шаг 2 создаем временную приоритетную очередь на минимальной куче и добавляем в нее целевую клетку
        var openQueue = new NativeMinHeap(total, Allocator.Temp);
        openQueue.Push(targetIdx, 0);

        // шаг 7 повторяем извлечение и обновление соседей пока приоритетная очередь не опустеет
        while (openQueue.Count > 0)
        {
            // шаг 3 извлекаем из очереди клетку с наименьшей стоимостью пути до цели
            HeapNode currentNode = openQueue.PopMin();
            int currentIdx = currentNode.CellIndex;
            FlowFieldCell currentCell = cells[currentIdx];

            // пропускаем устаревшую запись очереди если до этой клетки уже успели найти еще более дешевый маршрут
            if (currentNode.Cost > currentCell.BestCost) continue;

            int2 currentCoord = new int2(currentIdx % grid.Width, currentIdx / grid.Width);

            // шаг 4 проверяем всех 8 соседей текущей клетки
            for (int dir = 0; dir < 8; dir++)
            {
                int2 neighborCoord = currentCoord + FlowFieldGridHelper.GetNeighborOffset(dir);
                // проверяем находится ли сосед в пределах навигационной сетки
                if (!FlowFieldGridHelper.IsInsideGrid(neighborCoord, in grid)) continue;

                int neighborIdx = FlowFieldGridHelper.ToFlatIndex(neighborCoord, grid.Width);
                FlowFieldCell neighborCell = cells[neighborIdx];
                // пропускаем непроходимые клетки
                if (!neighborCell.Walkable) continue;

                // проверяем разрешен ли непосредственный переход от соседа к текущей клетке по маске boxcast
                int oppositeDir = FlowFieldGridHelper.GetOppositeDirection(dir);
                if ((neighborCell.AllowedNeighborsMask & (1 << oppositeDir)) == 0) continue;

                // шаг 5 рассчитываем стоимость пути от соседа к цели через текущую клетку с учетом множителя поверхности
                int transitionCost = FlowFieldGridHelper.GetStepBaseCost(oppositeDir) * currentCell.CostMultiplier;
                int newCost = currentCell.BestCost + transitionCost;

                // шаг 6 если новая стоимость меньше записанной обновляем цену направление к текущей клетке и кладем соседа в очередь
                if (newCost < neighborCell.BestCost)
                {
                    neighborCell.BestCost = newCost;
                    float2 toCurrent = new float2(currentCoord.x - neighborCoord.x, currentCoord.y - neighborCoord.y);
                    neighborCell.Direction = math.normalizesafe(toCurrent);
                    cells[neighborIdx] = neighborCell;
                    openQueue.Push(neighborIdx, newCost);
                }
            }
        }

        // дополнительно сглаживаем векторы направлений по градиенту цен соседей чтобы агенты шли плавнее по диагоналям
        SmoothDirections(in grid, ref cells);
        openQueue.Dispose();
    }
```
**Подробнейший разбор по шагам (сверяй прямо со стр. 2–3 шпаргалки!):**
- **Шаг 1 (строки 284–298):** всем 576 клеткам ставим `BestCost = int.MaxValue` («бесконечность»), а самой клетке цели ставим `BestCost = 0`.
- **Шаг 2 (строки 301–302):** создаём временную кучу `NativeMinHeap` с `Allocator.Temp` (память на один кадр) и кладём в неё цель: `openQueue.Push(targetIdx, 0)`.
- **Шаг 3 (строки 308–313):** вынимаем из верхушки кучи клетку с самой маленькой ценой `PopMin()`.
  - Зачем строка `if (currentNode.Cost > currentCell.BestCost) continue;`?
  - Представь, что клетку №5 сначала положили в кучу с ценой `28` (через болото), а чуть позже нашли путь в обход за `20` и **снова** положили клетку №5 в кучу с ценой `20`. Куча сначала вытащит `20` (она дешевле!) и обработает её. Когда потом дойдёт очередь до старой записи `28`, эта строчка увидит `28 > 20` и просто выкинет дубликат! Так нам не нужно писать сложный метод «измени приоритет внутри кучи».
- **Строка 315:** разворачиваем линейный индекс `currentIdx` обратно в `(x, z)`: `x = currentIdx % Width`, `z = currentIdx / Width`.
- **Шаг 4 (строки 318–331):** проверяем каждого из 8 соседей:
  1. Внутри сетки (`IsInsideGrid`)?
  2. Проходим (`neighborCell.Walkable`)?
  3. Разрешён ли шаг **от соседа к текущей клетке** (`oppositeDir`) в битовой маске `neighborCell.AllowedNeighborsMask`?
- **Шаг 5 (строки 334–335):** считаем новую цену пути из соседа до цели, если пойти через `currentCell`:
  - `transitionCost = (10 или 14) * currentCell.CostMultiplier` (если `currentCell` — болото, вход в него стоит `20` или `28` вместо `10` или `14`!).
  - `newCost = currentCell.BestCost + transitionCost`.
- **Шаг 6 (строки 338–345):** если `newCost < neighborCell.BestCost` (нашли путь короче прежнего!):
  - обновляем `BestCost`;
  - записываем стрелку `Direction` **из соседа в сторону текущей клетки** (`currentCoord - neighborCoord`, нормализованную до длины 1);
  - сохраняем структуру обратно в буфер `cells[neighborIdx] = neighborCell`;
  - кладём соседа в приоритетную очередь `openQueue.Push(neighborIdx, newCost)`.
- **Шаг 7 (строки 305, 350–351):** крутим `while`, пока очередь не опустеет. Затем вызываем `SmoothDirections` и **обязательно** освобождаем память кучи `openQueue.Dispose()`.

---

### Блок 8: `SmoothDirections` (строки 354–390)
```csharp
    // уточняет вектор направления клетки выбирая самого дешевого доступного соседа с учетом цен вокруг
    static void SmoothDirections(in FlowFieldGridData grid, ref DynamicBuffer<FlowFieldCell> cells)
    {
        for (int z = 0; z < grid.Height; z++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int2 coord = new int2(x, z);
                int idx = FlowFieldGridHelper.ToFlatIndex(coord, grid.Width);
                FlowFieldCell cell = cells[idx];
                // целевую и недостижимые клетки не меняем
                if (!cell.Walkable || cell.BestCost == 0 || cell.BestCost == int.MaxValue) continue;

                int bestNeighborCost = cell.BestCost;
                float2 bestDir = cell.Direction;

                // ищем среди разрешенных переходов клетку с минимальной итоговой ценой до цели
                for (int dir = 0; dir < 8; dir++)
                {
                    if ((cell.AllowedNeighborsMask & (1 << dir)) == 0) continue;
                    int2 offset = FlowFieldGridHelper.GetNeighborOffset(dir);
                    int2 neighborCoord = coord + offset;
                    if (!FlowFieldGridHelper.IsInsideGrid(neighborCoord, in grid)) continue;

                    int neighborCost = cells[FlowFieldGridHelper.ToFlatIndex(neighborCoord, grid.Width)].BestCost;
                    if (neighborCost < bestNeighborCost)
                    {
                        bestNeighborCost = neighborCost;
                        bestDir = math.normalizesafe(new float2(offset.x, offset.y));
                    }
                }

                cell.Direction = bestDir;
                cells[idx] = cell;
            }
        }
    }
```
**Разбор:**
- Когда волна уже рассчитала **точные финальные `BestCost`** для каждой клетки, проходим по сетке ещё раз: для каждой клетки смотрим на всех её разрешённых соседей и направляем стрелку `Direction` прямо на соседа с **самым маленьким `BestCost`**.
- Зачем это нужно? Чтобы маршруты получались максимально прямыми и плавными, без лишних «лесенок».

---

### Блок 9: `HeapNode` и `NativeMinHeap` (строки 392–457)
```csharp
    // узел приоритетной очереди хранящий линейный индекс клетки и ее стоимость
    struct HeapNode
    {
        public int CellIndex;
        public int Cost;
    }

    // компактная бинарная минимальная куча на nativelist для работы внутри burst без управляемых аллокаций
    struct NativeMinHeap
    {
        NativeList<HeapNode> items;

        public int Count => items.Length;

        public NativeMinHeap(int initialCapacity, Allocator allocator)
        {
            items = new NativeList<HeapNode>(initialCapacity, allocator);
        }

        // добавляет элемент в конец кучи и поднимает его вверх пока его стоимость меньше родительской
        public void Push(int cellIndex, int cost)
        {
            items.Add(new HeapNode { CellIndex = cellIndex, Cost = cost });
            int child = items.Length - 1;
            while (child > 0)
            {
                int parent = (child - 1) >> 1;
                if (items[child].Cost >= items[parent].Cost) break;
                HeapNode tmp = items[parent];
                items[parent] = items[child];
                items[child] = tmp;
                child = parent;
            }
        }

        // извлекает корневой узел с минимальной стоимостью и восстанавливает порядок бинарной кучи сверху вниз
        public HeapNode PopMin()
        {
            HeapNode root = items[0];
            int lastIndex = items.Length - 1;
            items[0] = items[lastIndex];
            items.RemoveAtSwapBack(lastIndex);

            int parent = 0;
            int count = items.Length;
            while (true)
            {
                int left = (parent << 1) + 1;
                if (left >= count) break;
                int right = left + 1;
                int smallest = (right < count && items[right].Cost < items[left].Cost) ? right : left;
                if (items[parent].Cost <= items[smallest].Cost) break;
                HeapNode tmp = items[parent];
                items[parent] = items[smallest];
                items[smallest] = tmp;
                parent = smallest;
            }

            return root;
        }

        public void Dispose()
        {
            if (items.IsCreated) items.Dispose();
        }
    }
```
**Разбор на пальцах:**
- `HeapNode` — пара `(номер клетки, её цена)`.
- `items` — неуправляемый `NativeList<HeapNode>` (работает в Burst, не нагружает сборщик мусора GC).
- **`Push` (добавить и поднять наверх):**
  1. Кладём новый элемент в самый конец списка (`child = items.Length - 1`).
  2. Находим его родителя: `parent = (child - 1) >> 1` (то же самое, что `(child - 1) / 2`).
  3. Если наш элемент дороже или равен родителю (`>=`) — порядок кучи не нарушен, выходим (`break`).
  4. Если дешевле — меняем местами с родителем и повторяем, пока не дойдём до корня `0`.
- **`PopMin` (забрать минимум из верхушки и опустить замену вниз):**
  1. Запоминаем верхушку `root = items[0]` — это **гарантированно самый дешёвый элемент во всей очереди**.
  2. Переносим последний элемент списка на место `[0]` и удаляем хвост (`RemoveAtSwapBack`).
  3. Сравниваем нового жильца в `parent = 0` с двумя его детьми `left = parent * 2 + 1` и `right = left + 1`.
  4. Выбираем меньшего из двух детей (`smallest`).
  5. Если `parent` уже меньше или равен `smallest` — порядок восстановлен (`break`). Иначе меняем местами и спускаемся глубже.
  6. Возвращаем `root`.
- `Dispose()` — освобождает `NativeList` по завершении расчёта.

---
## 2.4. `Practice6StateSystems.cs` (ПОДРОБНЫЙ РАЗБОР STATE MACHINE)

Это главный скрипт **2-й части задания**. В нём лежат **3 пары «Система + Джоба»** — по одной паре на каждое из трёх состояний агента:
1. `UnitMoveStateSystem` + `UnitMoveStateJob` — состояние **Бег** (`UnitMoveToTargetState`).
2. `UnitRestStateSystem` + `UnitRestStateJob` — состояние **Отдых** (`UnitRestState`).
3. `UnitAttackStateSystem` + `UnitAttackStateJob` — состояние **Атака** (`UnitAttackState`).

---

### Блок 1: Система `UnitMoveStateSystem` (строки 7–48)
```csharp
// система состояния движения обрабатывает только те сущности у которых сейчас включен тег unitmovetotargetstate
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(FlowFieldBuildSystem))]
public partial struct UnitMoveStateSystem : ISystem
{
    public void OnCreate(ref SystemState state)
    {
        // запускаем систему только в сцене шестой практики при наличии сетки и общей цели
        state.RequireForUpdate<Practice6Config>();
        state.RequireForUpdate<FlowFieldGridData>();
        state.RequireForUpdate<Pr6TargetTag>();
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        // получаем сущность навигационной сетки и проверяем что поле направлений уже рассчитано
        Entity gridEntity = SystemAPI.GetSingletonEntity<FlowFieldGridData>();
        FlowFieldGridData gridData = SystemAPI.GetComponent<FlowFieldGridData>(gridEntity);
        if (!gridData.IsFieldBuilt) return;

        // считываем мировую позицию общей цели для проверки достижения радиуса атаки
        Entity targetEntity = SystemAPI.GetSingletonEntity<Pr6TargetTag>();
        float3 targetPos = SystemAPI.GetComponent<LocalTransform>(targetEntity).Position;

        // подготавливаем burst джобу состояния бега и передаем таблицы остальных состояний для переключения
        var job = new UnitMoveStateJob
        {
            RestStateLookup = SystemAPI.GetComponentLookup<UnitRestState>(false),
            AttackStateLookup = SystemAPI.GetComponentLookup<UnitAttackState>(false),
            GridCellsLookup = SystemAPI.GetBufferLookup<FlowFieldCell>(true),
            GridEntity = gridEntity,
            GridData = gridData,
            TargetPosition = targetPos,
            DeltaTime = SystemAPI.Time.DeltaTime
        };

        // планируем выполнение на рабочем потоке последовательно чтобы безопасно менять битовые маски состояний в чанке
        state.Dependency = job.Schedule(state.Dependency);
    }
}
```
**Разбор:**
- `[UpdateAfter(typeof(FlowFieldBuildSystem))]` — сначала в кадре строится/обновляется Flow Field, и только потом агенты читают стрелки.
- `if (!gridData.IsFieldBuilt) return;` — пока сетка на самом 1-м кадре не готова, агенты ждут.
- В `UnitMoveStateJob` передаются 3 «справочника» (`Lookup`):
  - `RestStateLookup = SystemAPI.GetComponentLookup<UnitRestState>(false)` — доступ на **запись** (`isReadOnly = false`), чтобы включать отдых.
  - `AttackStateLookup = SystemAPI.GetComponentLookup<UnitAttackState>(false)` — доступ на **запись**, чтобы включать атаку.
  - `GridCellsLookup = SystemAPI.GetBufferLookup<FlowFieldCell>(true)` — доступ **только на чтение** (`isReadOnly = true`), чтобы читать стрелки сетки.
- **Почему `job.Schedule(state.Dependency)`, а не `ScheduleParallel`?**
  - `Schedule` всё равно выполняет джобу **на фоновом рабочем потоке под Burst** (не тормозит главный поток).
  - При этом в Unity биты `IEnableableComponent` хранятся упакованными по 64 сущности в одно 64-битное число (`ulong`). Если два потока одновременно через `ComponentLookup` будут менять биты двух соседних агентов в одном и том же чанке, возможна гонка потоков. `Schedule` полностью исключает гонку и при этом сохраняет Burst-скорость!

---

### Блок 2: `UnitMoveStateJob` — переходы из Бега в Атаку и Отдых (строки 50–92)
```csharp
// джоба состояния движения идет по векторам flow field расходует выносливость и проверяет условия перехода в отдых или атаку
[BurstCompile]
[WithAll(typeof(Pr6UnitTag))]
public partial struct UnitMoveStateJob : IJobEntity
{
    // атрибут разрешает запись в таблицы соседних тегов состояний для вызова getenabledrefrw как в примере из шпаргалки
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitRestState> RestStateLookup;
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitAttackState> AttackStateLookup;
    // буфер клеток поля направлений передается только для чтения
    [ReadOnly] public BufferLookup<FlowFieldCell> GridCellsLookup;
    public Entity GridEntity;
    public FlowFieldGridData GridData;
    public float3 TargetPosition;
    public float DeltaTime;

    // параметр enabledrefrw гарантирует что метод сработает только для агентов с включенным unitmovetotargetstate
    void Execute(
        Entity entity,
        EnabledRefRW<UnitMoveToTargetState> moveState,
        ref LocalTransform transform,
        in Pr6MovementData movement,
        ref Pr6StaminaData stamina)
    {
        // считаем горизонтальное расстояние от агента до общей цели в плоскости xz
        float3 toTarget = TargetPosition - transform.Position;
        toTarget.y = 0f;
        float distanceToTarget = math.length(toTarget);

        // условие перехода 1 если агент дошел до радиуса остановки переключаем стейт машину из бега в атаку
        if (distanceToTarget <= movement.StoppingDistance)
        {
            var attackState = AttackStateLookup.GetEnabledRefRW<UnitAttackState>(entity);
            StateMachineUtility.SwitchState(moveState, attackState);
            return;
        }

        // условие перехода 2 если запас выносливости исчерпан переключаем стейт машину из бега в отдых
        if (stamina.Current <= 0.01f)
        {
            var restState = RestStateLookup.GetEnabledRefRW<UnitRestState>(entity);
            StateMachineUtility.SwitchState(moveState, restState);
            return;
        }
```
**Разбор:**
- **Магия `EnabledRefRW<UnitMoveToTargetState> moveState` в параметрах `Execute`:**
  - Генератор кода `IJobEntity` видит этот параметр и **сам автоматически добавляет фильтр** «обрабатывать только сущности, у которых `UnitMoveToTargetState` сейчас **включён** (`true`)»!
  - Поэтому агенты, которые сейчас отдыхают или атакуют, сюда вообще **не попадают**.
- `in Pr6MovementData` — только чтение скорости; `ref LocalTransform` и `ref Pr6StaminaData` — чтение и запись позиции и стамины.
- **Переход 1 (строки 79–84):** если горизонтальная дистанция до цели `<= StoppingDistance` → достаём выключатель `attackState` для этого `entity` через `AttackStateLookup.GetEnabledRefRW<UnitAttackState>(entity)`, вызываем `StateMachineUtility.SwitchState(moveState, attackState)` (`moveState` становится `false`, `attackState` становится `true`) и выходим (`return`).
- **Переход 2 (строки 87–92):** если стамина упала до `<= 0.01f` → точно так же переключаем `moveState` (`false`) → `restState` (`true`) и выходим (`return`).

---

### Блок 3: `UnitMoveStateJob` — движение по Flow Field и `FindFallbackDirection` (строки 94–166)
```csharp
        // получаем буфер рассчитанных клеток поля направлений
        DynamicBuffer<FlowFieldCell> cells = GridCellsLookup[GridEntity];
        // определяем в какой клетке сетки сейчас находится агент
        int2 rawCell = FlowFieldGridHelper.WorldToCell(transform.Position, in GridData);
        int2 cellCoord = math.clamp(rawCell, new int2(0, 0), new int2(GridData.Width - 1, GridData.Height - 1));
        FlowFieldCell currentCell = cells[FlowFieldGridHelper.ToFlatIndex(cellCoord, GridData.Width)];

        float3 moveDir = float3.zero;

        // в целевой клетке или совсем рядом с целью направляем агента прямо на координаты цели
        if (math.all(cellCoord == GridData.LastTargetCell) || distanceToTarget <= GridData.CellSize * 1.25f)
        {
            moveDir = math.normalizesafe(toTarget);
        }
        // иначе если для текущей клетки рассчитан вектор flow field ведем агента в центр следующей клетки по этому направлению
        else if (math.lengthsq(currentCell.Direction) > 0.0001f)
        {
            float3 cellCenter = FlowFieldGridHelper.CellToWorldCenter(cellCoord, in GridData, transform.Position.y);
            float3 nextPoint = cellCenter + new float3(currentCell.Direction.x, 0f, currentCell.Direction.y) * GridData.CellSize;
            float3 steer = nextPoint - transform.Position;
            steer.y = 0f;
            moveDir = math.normalizesafe(steer);
        }
        // запасной выход если агент случайно оказался на границе непроходимой клетки ищем ближайшего проходимого соседа с минимальной ценой
        else
        {
            moveDir = FindFallbackDirection(cellCoord, transform.Position, in GridData, in cells);
        }

        // если клетка относится к болоту скорость движения пропорционально ниже согласно множителю цены поверхности
        float surfaceSpeedFactor = currentCell.CostMultiplier > 1 ? 1f / currentCell.CostMultiplier : 1f;
        // ограничиваем шаг оставшимся расстоянием до радиуса атаки чтобы агент не перепрыгивал цель
        float maxStep = math.max(0f, distanceToTarget - movement.StoppingDistance + 0.02f);
        float stepLength = math.min(movement.Speed * surfaceSpeedFactor * DeltaTime, maxStep);

        // смещаем и плавно поворачиваем агента вдоль выбранного направления маршрута
        if (math.lengthsq(moveDir) > 0.0001f)
        {
            transform.Position += moveDir * stepLength;
            transform.Rotation = quaternion.LookRotationSafe(moveDir, math.up());
        }

        // тратим выносливость за время бега не опуская значение ниже нуля
        stamina.Current = math.max(0f, stamina.Current - stamina.DrainRate * DeltaTime);
    }

    // находит направление к ближайшей соседней достижимой клетке если агент задел край стены
    static float3 FindFallbackDirection(int2 cellCoord, float3 pos, in FlowFieldGridData grid, in DynamicBuffer<FlowFieldCell> cells)
    {
        int bestCost = int.MaxValue;
        float3 bestCenter = pos;

        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int2 candidate = cellCoord + new int2(dx, dz);
                if (!FlowFieldGridHelper.IsInsideGrid(candidate, in grid)) continue;
                FlowFieldCell c = cells[FlowFieldGridHelper.ToFlatIndex(candidate, grid.Width)];
                if (!c.Walkable || c.BestCost == int.MaxValue) continue;
                if (c.BestCost < bestCost)
                {
                    bestCost = c.BestCost;
                    bestCenter = FlowFieldGridHelper.CellToWorldCenter(candidate, in grid, pos.y);
                }
            }
        }

        float3 delta = bestCenter - pos;
        delta.y = 0f;
        return math.normalizesafe(delta);
    }
}
```
**Разбор:**
1. Открываем буфер клеток `cells = GridCellsLookup[GridEntity]` и за $O(1)$ (мгновенно!) узнаём клетку `currentCell`, в которой сейчас стоит шарик.
2. **Выбираем направление `moveDir` (3 случая):**
   - **Случай А (уже в клетке цели или ближе `1.25` метра):** идём прямо к точным координатам `TargetPosition` (в клетке цели стрелка `Direction` нулевая, потому что `BestCost == 0`).
   - **Случай Б (обычная клетка на маршруте):** берём центр нашей клетки `cellCenter`, сдвигаем его на 1 клетку вдоль `currentCell.Direction` → получаем центр **следующей клетки** `nextPoint`, и направляем шарик прямо к нему (`steer = nextPoint - transform.Position`).
     *Почему это круто?* Такой приём автоматически удерживает шарик по центру коридора и не даёт ему цеплять углы стен!
   - **Случай В (`FindFallbackDirection`):** страховка! Если вдруг агент заспавнился прямо на краешке непроходимой клетки (где `Direction == 0`), мы осматриваем квадрат `3×3` вокруг него и выводим его в центр ближайшей проходимой клетки с минимальным `BestCost`. Агент никогда не застрянет!
3. **Учёт болота (строка 124):** если `CostMultiplier == 2`, `surfaceSpeedFactor = 0.5f` — агент реально идёт по болоту в 2 раза медленнее (полное соответствие теории!).
4. **Защита от перелёта (строки 126–127):** `maxStep` не даёт за 1 кадр «перескочить» сквозь радиус `StoppingDistance`.
5. Обновляем `transform.Position`, поворачиваем шарик по ходу движения (`LookRotationSafe`) и уменьшаем `stamina.Current`.

---

### Блок 4: Система и джоба отдыха `UnitRestStateSystem` + `UnitRestStateJob` (строки 168–235)
```csharp
// отдельная система состояния отдыха отрабатывает только для агентов у которых включен тег unitreststate
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(UnitMoveStateSystem))]
public partial struct UnitRestStateSystem : ISystem
{
    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<Practice6Config>();
        state.RequireForUpdate<Pr6TargetTag>();
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        Entity targetEntity = SystemAPI.GetSingletonEntity<Pr6TargetTag>();
        float3 targetPos = SystemAPI.GetComponent<LocalTransform>(targetEntity).Position;

        var job = new UnitRestStateJob
        {
            MoveStateLookup = SystemAPI.GetComponentLookup<UnitMoveToTargetState>(false),
            AttackStateLookup = SystemAPI.GetComponentLookup<UnitAttackState>(false),
            TargetPosition = targetPos,
            DeltaTime = SystemAPI.Time.DeltaTime
        };

        state.Dependency = job.Schedule(state.Dependency);
    }
}

// джоба состояния отдыха держит агента на месте восстанавливает стамину и возвращает его в бег после накопления 50 процентов сил
[BurstCompile]
[WithAll(typeof(Pr6UnitTag))]
public partial struct UnitRestStateJob : IJobEntity
{
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitMoveToTargetState> MoveStateLookup;
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitAttackState> AttackStateLookup;
    public float3 TargetPosition;
    public float DeltaTime;

    void Execute(
        Entity entity,
        EnabledRefRW<UnitRestState> restState,
        in LocalTransform transform,
        in Pr6MovementData movement,
        ref Pr6StaminaData stamina)
    {
        // если цель переставили прямо к отдыхающему агенту он сразу переходит в состояние атаки
        float3 toTarget = TargetPosition - transform.Position;
        toTarget.y = 0f;
        if (math.length(toTarget) <= movement.StoppingDistance)
        {
            var attackState = AttackStateLookup.GetEnabledRefRW<UnitAttackState>(entity);
            StateMachineUtility.SwitchState(restState, attackState);
            return;
        }

        // стоя на месте агент накапливает выносливость но не выше максимального запаса
        stamina.Current = math.min(stamina.Max, stamina.Current + stamina.RecoveryRate * DeltaTime);

        // когда восстановлена хотя бы половина выносливости выключаем отдых и снова включаем состояние движения к цели
        if (stamina.Current >= stamina.Max * 0.5f)
        {
            var moveState = MoveStateLookup.GetEnabledRefRW<UnitMoveToTargetState>(entity);
            StateMachineUtility.SwitchState(restState, moveState);
        }
    }
}
```
**Разбор:**
- Запускается строго **после** `UnitMoveStateSystem`.
- В `Execute` указан `EnabledRefRW<UnitRestState> restState` — значит обрабатываются **только отдыхающие агенты**.
- `transform` передан с модификатором `in` (только чтение) — в состоянии отдыха агент физически не может двигаться.
- Если пользователь кнопкой переставил цель прямо рядом с отдыхающим шариком — сразу переключаемся `restState → attackState`.
- Иначе копим `stamina.Current` со скоростью `RecoveryRate` (не выше `Max`).
- Как только восстановили **50% (`stamina.Max * 0.5f`)** — вызываем `StateMachineUtility.SwitchState(restState, moveState)`, и агент снова бежит по Flow Field!

---

### Блок 5: Система и джоба атаки `UnitAttackStateSystem` + `UnitAttackStateJob` (строки 237–324)
```csharp
// отдельная система состояния атаки обрабатывает только тех агентов у которых включен тег unitattackstate
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(UnitRestStateSystem))]
public partial struct UnitAttackStateSystem : ISystem
{
    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<Practice6Config>();
        state.RequireForUpdate<Pr6TargetTag>();
        state.RequireForUpdate<Practice6Commands>();
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        Entity targetEntity = SystemAPI.GetSingletonEntity<Pr6TargetTag>();
        float3 targetPos = SystemAPI.GetComponent<LocalTransform>(targetEntity).Position;
        Entity commandEntity = SystemAPI.GetSingletonEntity<Practice6Commands>();

        var job = new UnitAttackStateJob
        {
            MoveStateLookup = SystemAPI.GetComponentLookup<UnitMoveToTargetState>(false),
            CommandsLookup = SystemAPI.GetComponentLookup<Practice6Commands>(false),
            CommandEntity = commandEntity,
            TargetPosition = targetPos,
            DeltaTime = SystemAPI.Time.DeltaTime
        };

        state.Dependency = job.Schedule(state.Dependency);
    }
}

// джоба состояния атаки поворачивает агента к цели считает удары и возвращает агента в поиск пути если цель переместили
[BurstCompile]
[WithAll(typeof(Pr6UnitTag))]
public partial struct UnitAttackStateJob : IJobEntity
{
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitMoveToTargetState> MoveStateLookup;
    [NativeDisableParallelForRestriction] public ComponentLookup<Practice6Commands> CommandsLookup;
    public Entity CommandEntity;
    public float3 TargetPosition;
    public float DeltaTime;

    void Execute(
        Entity entity,
        EnabledRefRW<UnitAttackState> attackState,
        ref LocalTransform transform,
        in Pr6MovementData movement,
        ref Pr6StaminaData stamina,
        ref Pr6AttackData attack)
    {
        float3 toTarget = TargetPosition - transform.Position;
        toTarget.y = 0f;
        float distance = math.length(toTarget);

        // если цель сдвинули дальше радиуса остановки с небольшим запасом переключаем стейт машину обратно в движение по новому flow field
        if (distance > movement.StoppingDistance * 1.15f)
        {
            attack.Timer = 0f;
            var moveState = MoveStateLookup.GetEnabledRefRW<UnitMoveToTargetState>(entity);
            StateMachineUtility.SwitchState(attackState, moveState);
            return;
        }

        // разворачиваем стоящего у базы агента лицом к цели
        if (distance > 0.001f)
        {
            transform.Rotation = quaternion.LookRotationSafe(toTarget / distance, math.up());
        }

        // возле базы агент также постепенно восстанавливает силы чтобы быть готовым к погоне при смене позиции цели
        stamina.Current = math.min(stamina.Max, stamina.Current + stamina.RecoveryRate * 0.5f * DeltaTime);

        // накапливаем таймер удара и фиксируем атаку по истечении интервала
        attack.Timer += DeltaTime;
        if (attack.Timer >= attack.AttackInterval)
        {
            attack.Timer -= attack.AttackInterval;
            attack.HitsDone++;

            // увеличиваем общий счетчик попаданий по цели для отображения в диагностике интерфейса
            Practice6Commands cmds = CommandsLookup[CommandEntity];
            cmds.TotalAttackHits++;
            CommandsLookup[CommandEntity] = cmds;
        }
    }
}
```
**Разбор:**
- Запускается после `UnitRestStateSystem`, обрабатывает **только атакующих агентов** (`EnabledRefRW<UnitAttackState>`).
- **Переход `Атака → Бег` (строки 294–300):** если пользователь нажал «Переместить цель» и расстояние стало больше `StoppingDistance * 1.15f` (запас `15%` называется *гистерезисом* — чтобы на самой границе радиуса агент не дёргался туда-сюда), мы обнуляем таймер удара и переключаем `attackState → moveState`!
- Если цель рядом: поворачиваем агента к ней, потихоньку восстанавливаем стамину, и каждые `AttackInterval` секунд засчитываем удар (`attack.HitsDone++` и общий `cmds.TotalAttackHits++`).

---
## 2.5. `Practice6CommandSystem.cs` (обработка кнопок UI внутри ECS)

### Полный код и разбор (строки 6–91)
```csharp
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

        // создаем запрошенное количество агентов в стартовой зоне противоположной текущему положению цели
        for (int i = 0; i < spawnCount; i++)
        {
            // если цель справа спавним агентов слева за стенами иначе справа чтобы путь всегда шел в обход препятствий
            float baseX = targetPos.x >= 0f ? -9.5f : 9.5f;
            float baseZ = targetPos.z >= 0f ? -7.5f : 7.5f;
            float3 spawnPos = new float3(
                baseX + random.NextFloat(-1.5f, 1.5f),
                0.5f,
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
```
**Разбор:**
- `[UpdateBefore(typeof(FlowFieldBuildSystem))]` — специально работает **до** пересчёта Flow Field, чтобы при нажатии «Переместить цель» поле перестроилось мгновенно в тот же кадр.
- **Перемещение цели (строки 28–35):** сбрасывает флаг `CycleTargetPosition = false`, берёт следующий из 4 углов карты по кругу `(index + 1) % 4` и записывает новую позицию прямо в `LocalTransform` цели.
- **Спавн агентов (строки 37–78):**
  1. Проверяем, что префаб существует и содержит `UnitMoveToTargetState`.
  2. Создаём `EntityCommandBuffer` (буфер отложенных команд) с аллокатором кадра `state.WorldUpdateAllocator`.
  3. Выбираем угол **напротив** цели (`targetPos.x >= 0 ? -9.5 : 9.5`), добавляем случайный разброс через `random.NextFloat`.
  4. Через `ecb` клонируем префаб (`Instantiate`), задаём позицию/масштаб `0.8f` и включаем ровно один тег `UnitMoveToTargetState = true`.
  5. **Важно (строки 75–77):** сначала сохраняем изменённый `random` и обнуляем `SpawnRequests = 0`, и только **после этого** вызываем `ecb.Playback(state.EntityManager)` — потому что `Playback` делает структурные изменения и делает прежние `RefRW`-ссылки недействительными!

---

## 2.6. `Practice6UI.cs` (интерфейс, бейджи состояний и стрелки Flow Field)

Это обычный `MonoBehaviour` на главном потоке. Он **не двигает** юнитов и **не считает** пути — он только читает данные из ECS для отображения и записывает флаги нажатий кнопок в `Practice6Commands`.

### Блок 1: Поля, стили и связь с миром ECS (строки 7–104)
```csharp
public class Practice6UI : MonoBehaviour
{
    World cachedWorld;
    EntityQuery commandQuery;
    bool hasQuery;
    public bool showFlowFieldInGame = true;

    GUIStyle labelStyle;
    GUIStyle buttonStyle;
    GUIStyle toggleStyle;
    GUIStyle badgeStyle;
    GUIStyle arrowStyle;

    void EnsureStyles() { /* настройка крупных шрифтов 15-18 pt один раз */ }

    bool EnsureReady()
    {
        var current = World.DefaultGameObjectInjectionWorld;
        if (current == null || !current.IsCreated) return false;

        if (!hasQuery || cachedWorld != current)
        {
            ReleaseQuery();
            cachedWorld = current;
            commandQuery = cachedWorld.EntityManager.CreateEntityQuery(typeof(Practice6Commands));
            hasQuery = true;
        }

        return commandQuery.CalculateEntityCount() == 1;
    }

    public void RequestSpawn(int amount = 3)
    {
        if (!EnsureReady()) return;
        var em = cachedWorld.EntityManager;
        Entity entity = commandQuery.GetSingletonEntity();
        var commands = em.GetComponentData<Practice6Commands>(entity);
        commands.SpawnRequests += Mathf.Max(1, amount);
        em.SetComponentData(entity, commands);
    }

    public void RequestCycleTarget()
    {
        if (!EnsureReady()) return;
        var em = cachedWorld.EntityManager;
        Entity entity = commandQuery.GetSingletonEntity();
        var commands = em.GetComponentData<Practice6Commands>(entity);
        commands.CycleTargetPosition = true;
        em.SetComponentData(entity, commands);
    }
```
**Разбор:**
- `EnsureReady()` — проверяет, жив ли игровой мир ECS (`DefaultGameObjectInjectionWorld`) и загрузилась ли ровно одна сущность с `Practice6Commands` из `SubScene`.
- `RequestSpawn` и `RequestCycleTarget` — читают копию структуры `Practice6Commands`, меняют в ней счётчик/флаг и записывают обратно через `em.SetComponentData`.

### Блок 2: `OnGUI()` — панель управления и подсчёт состояний (строки 106–166)
```csharp
    void OnGUI()
    {
        EnsureStyles();
        bool ready = EnsureReady();

        if (ready)
        {
            if (showFlowFieldInGame) DrawFlowFieldOverlay();
            DrawUnitsOverlay();
        }

        float panelWidth = Mathf.Min(420f, Screen.width - 24f);
        GUILayout.BeginArea(new Rect(14, 14, panelWidth, 230), GUI.skin.box);
        GUILayout.Space(6);

        if (ready)
        {
            var em = cachedWorld.EntityManager;
            em.CompleteAllTrackedJobs();

            using var unitsQuery = em.CreateEntityQuery(typeof(Pr6UnitTag));
            using var units = unitsQuery.ToEntityArray(Allocator.Temp);

            int moveCount = 0;
            int restCount = 0;
            int attackCount = 0;

            foreach (Entity u in units)
            {
                if (em.IsComponentEnabled<UnitMoveToTargetState>(u)) moveCount++;
                else if (em.IsComponentEnabled<UnitRestState>(u)) restCount++;
                else if (em.IsComponentEnabled<UnitAttackState>(u)) attackCount++;
            }

            GUILayout.Label($"Бег: {moveCount}   |   Отдых: {restCount}   |   Атака: {attackCount}", labelStyle);
            GUILayout.Space(8);

            if (GUILayout.Button("Добавить агентов (+3)", buttonStyle, GUILayout.Height(48)))
                RequestSpawn(3);

            GUILayout.Space(6);

            if (GUILayout.Button("Переместить цель", buttonStyle, GUILayout.Height(48)))
                RequestCycleTarget();

            GUILayout.Space(8);
            showFlowFieldInGame = GUILayout.Toggle(showFlowFieldInGame, " Показать стрелки пути", toggleStyle);
        }
        else
        {
            GUILayout.Label("Загрузка сцены ECS...", labelStyle);
        }

        GUILayout.EndArea();
    }
```
**Разбор:**
- `em.CompleteAllTrackedJobs()` — дожидаемся окончания фоновых джоб, прежде чем читать компоненты на главном потоке.
- Берём всех агентов (`Pr6UnitTag`) и для каждого спрашиваем у `EntityManager`: какой из трёх enableable-тегов включён (`IsComponentEnabled<...>`) — и показываем живой счётчик `Бег | Отдых | Атака`.
- `using var` автоматически вызывает `Dispose()` у временных `unitsQuery` и `units` при выходе из блока (нет утечек памяти!).

### Блок 3: `DrawUnitsOverlay`, `DrawFlowFieldOverlay`, `OnDrawGizmos`, `DirectionToArrow`, `ReleaseQuery` (строки 168–342)
- **`DrawUnitsOverlay()` (строки 169–219):** переводит 3D-позицию каждого шарика в экранные координаты (`Camera.main.WorldToScreenPoint`), читает `IsComponentEnabled` и рисует над шариком полоску выносливости и цветную подпись: голубую **«Бег»**, жёлтую **«Отдых»** или оранжевую **«Атака»**.
- **`DrawFlowFieldOverlay()` (строки 222–265):** читает `DynamicBuffer<FlowFieldCell>` на сущности сетки и для каждой второй проходимой клетки проецирует на экран стрелку направления (`→ ↗ ↑ ↖ ← ↙ ↓ ↘`) или звёздочку `★` на целевой клетке. Клетки болота (`CostMultiplier > 1`) подкрашены зелёным.
- **`OnDrawGizmos()` (строки 268–308):** дополнительно рисует в редакторе (вкладка **Scene**) красные квадраты на непроходимых клетках и голубые/зелёные линии векторов `Direction` во всех 576 клетках.
- **`DirectionToArrow(float2 dir)` (строки 311–328):** вычисляет угол вектора через `atan2`, делит круг `360°` на 8 секторов по `45°` и выбирает нужную стрелку.
- **`ReleaseQuery()` и `OnDisable()` (строки 331–341):** освобождают кешированный `commandQuery` при выключении объекта или выходе из Play Mode.

---

# ЧАСТЬ 3. РЕЗЮМЕ И ШПАРГАЛКА ДЛЯ ЗАЩИТЫ

## 3.1. Все 9 скриптов за 30 секунд (что где лежит)

- `Practice6Components.cs` — структуры данных, слои, 3 `IEnableableComponent`-тега, `IStateTag` и `StateMachineUtility`.
- `FlowFieldBuildSystem.cs` — **Поиск пути:** `CheckBox` (стены/болото) + `BoxCast` (переходы между 8 соседями) + расчёт Flow Field через кучу `NativeMinHeap`.
- `Practice6StateSystems.cs` — **State Machine:** 3 отдельные Burst-системы (`Бег`, `Отдых`, `Атака`), переключающие теги через `SwitchState`.
- `Practice6UnitAuthoring.cs` — запекает агента с тремя тегами (включает только `UnitMoveToTargetState`).
- `Practice6GridAuthoring.cs` — запекает сетку `24×24`, буфер 576 клеток и ссылку на префаб.
- `Practice6ObstacleAuthoring.cs` — запекает `BoxCollider` стен и болота.
- `Practice6TargetAuthoring.cs` — вешает метку цели `Pr6TargetTag`.
- `Practice6CommandSystem.cs` — обрабатывает кнопки переноса цели и спавна через `ECB`.
- `Practice6UI.cs` — кнопки, бейджи состояний и визуализация стрелок поля.

---

## 3.2. Топ самых важных мест в коде (куда тыкать на защите)

Если преподаватель скажет **«покажи в коде, где у тебя...»** — сразу открывай эти строки:

1. **Где теги состояний и утилита переключения:**
   `Practice6Components.cs`, строки `72–91` (`IStateTag`, 3 `IEnableableComponent`, `StateMachineUtility.SwitchState`).
2. **Где начальная настройка стейт-машины при запекании:**
   `Practice6UnitAuthoring.cs`, строки `47–53` (`AddComponent` + `SetComponentEnabled`).
3. **Где `CheckBox` проверяет клетки на стены и болото:**
   `FlowFieldBuildSystem.cs`, строки `183–191`.
4. **Где `BoxCast` проверяет проход между 8 соседями и запрещает срезать углы:**
   `FlowFieldBuildSystem.cs`, строки `231–243`.
5. **Где шаги 1–7 алгоритма Flow Field с ценами 10/14 и приоритетной очередью:**
   `FlowFieldBuildSystem.cs`, строки `279–352` (`CalculateFlowField`).
6. **Где агент берёт направление из Flow Field за $O(1)$:**
   `Practice6StateSystems.cs`, строки `95–116` (`GridCellsLookup[GridEntity]` → `WorldToCell` → `currentCell.Direction`).
7. **Где отдельные системы и переходы стейт-машины (`SwitchState`):**
   - `Бег → Атака` и `Бег → Отдых`: `Practice6StateSystems.cs`, строки `79–92`.
   - `Отдых → Бег` и `Отдых → Атака`: `Practice6StateSystems.cs`, строки `218–233`.
   - `Атака → Бег`: `Practice6StateSystems.cs`, строки `294–300`.

---

## 3.3. Готовый текст выступления на защиту (1–2 минуты)

> «В 6-й практике я реализовал две задачи в отдельной изолированной сцене, чтобы не конфликтовать с системами прошлых практик:
>
> **Первое — поиск пути.** Я выбрал алгоритм **Flow Field** (общее поле направлений), а не A*, потому что в нашем проекте все группы и волны агентов направляются к **одной общей цели**. В A* пришлось бы считать отдельный маршрут каждому агенту, а Flow Field рассчитывает карту стоимостей и векторов **один раз от цели**, после чего любой агент в своей джобе за $O(1)$ узнаёт свою клетку и двигается по готовому вектору.
>
> Построение сетки `24×24` сделано строго по методичке в `FlowFieldBuildSystem`: сначала через `collisionWorld.CheckBox` проверяется проходимость каждой клетки и отмечается зона болота с удвоенной ценой входа, затем через `collisionWorld.BoxCast` проверяются переходы к 8 соседям (чтобы агенты не срезали углы стен), а результаты хранятся в битовой маске клетки. Далее от целевой клетки (цена 0) с помощью Burst-совместимой приоритетной очереди на минимальной куче (`NativeMinHeap`) рассчитываются цены (10 по прямой, 14 по диагонали) и направления. Если кнопкой в интерфейсе перенести цель — поле автоматически перестраивается для новой клетки цели.
>
> **Второе — State Machine на `IEnableableComponent`.** Я вынес три состояния агента — **Бег (`UnitMoveToTargetState`)**, **Отдых (`UnitRestState`)** и **Атака (`UnitAttackState`)** — в отдельные включаемые теги с общим интерфейсом `IStateTag`. При запекании в `Practice6UnitAuthoring` включается только стартовый тег бега. Для каждого состояния написана отдельная Burst-система (`UnitMoveStateSystem`, `UnitRestStateSystem`, `UnitAttackStateSystem`), которая благодаря `EnabledRefRW<T>` автоматически обрабатывает только сущности с активным тегом. Переходы выполняются без структурных изменений через `StateMachineUtility.SwitchState` и `ComponentLookup.GetEnabledRefRW`: при истощении стамины агент уходит в Отдых, восстановив 50% возвращается в Бег, дойдя до цели переходит в Атаку, а если цель переместили — возвращается из Атаки обратно в Бег».

---

## 3.4. Частые вопросы преподавателя и короткие ответы

**1. Почему Flow Field, а не A*?**
> У нас много агентов идут к одной общей цели. Flow Field считает поле один раз на всю толпу, а чтение направления агентом стоит $O(1)$. A* выгоднее, когда у каждого агента своя уникальная цель.

**2. Зачем нужен `BoxCast`, если мы уже сделали `CheckBox` для каждой клетки?**
> Две соседние клетки могут быть проходимы сами по себе, но между ними может быть тонкая перегородка или угол стены при диагональном шаге. `BoxCast` проверяет именно сам проход от центра к центру с учётом габарита агента.

**3. Почему цены перехода 10 и 14, а не 1 и 1.4?**
> Диагональ квадрата со стороной 1 равна $\sqrt{2} \approx 1.414$. Умножая на 10, мы получаем целые числа `10` и `14`, которые быстрее и точнее сравнивать в приоритетной очереди без погрешностей `float`.

**4. Зачем нужна приоритетная очередь (куча `NativeMinHeap`), почему не обычный список/очередь?**
> Потому что переходы имеют разный вес (`10`, `14`, а через болото `20` и `28`). Приоритетная очередь всегда первой достаёт клетку с минимальной накопленной стоимостью, гарантируя нахождение самого дешёвого пути (в обход болота, если так выгоднее).

**5. Почему состояния сделаны на `IEnableableComponent`, а не через `AddComponent`/`RemoveComponent` или `enum + switch`?**
> - `AddComponent`/`RemoveComponent` вызывают структурные изменения (перенос сущности между чанками памяти) и требуют `EntityCommandBuffer`.
> - `IEnableableComponent` просто переключает 1 бит в чанке без перемещения памяти.
> - По сравнению с `enum + switch`, отдельные системы для каждого состояния чище архитектурно: система отдыха вообще не тратит время на перебор бегущих агентов, а теги состояний легко переиспользовать для разных типов врагов.

**6. Зачем в джобах состояний нужен `ComponentLookup` с `GetEnabledRefRW`?**
> В параметрах `Execute` стоит `EnabledRefRW` только **текущего** включённого состояния (чтобы запрос выбрал нужных агентов). Чтобы включить **другое** (сейчас выключенное) состояние на этой же сущности, мы достаём ссылку на его бит через `ComponentLookup.GetEnabledRefRW(entity)`.

**7. Почему `FlowFieldBuildSystem` не пересчитывает сетку каждый кадр?**
> Топология стен (`CheckBox`/`BoxCast`) строится 1 раз (`IsTopologyBuilt = true`), а сам Flow Field пересчитывается только если клетка цели отличается от `LastTargetCell`. В обычные кадры система сразу выходит по `if`.

**8. Зачем нужен `Practice6Config` и `RequireForUpdate<Practice6Config>()`?**
> Чтобы все системы 6-й практики автоматически отключались в сценах 1–5 практик и не мешали старым сценам.
