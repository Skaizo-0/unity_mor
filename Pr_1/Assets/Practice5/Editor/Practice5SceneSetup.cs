using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.Scenes;

// одноразовый инструмент копирует сцены без изменений ресурсов предыдущей практики
// это редакторский статический инструмент а не компонент игры он не нужен после сохранения готовых сцен
public static class Practice5SceneSetup
{
    // путь к основной сцене содержит камеру и обычный интерфейс
    public const string Main = "Assets/Practice5/Scenes/Practice5Scene.unity";
    // путь к subscene содержит игровые объекты для запекания
    public const string Sub = "Assets/Practice5/Scenes/Practice5SubScene.unity";

    // menuitem добавляет редакторский пункт меню tools practice 5
    [MenuItem("Tools/Practice 5/Create or open scene")]
    // метод доступен из меню и через batchmode executemethod
    public static void Build()
    {
        // предлагаем сохранить несохраненную работу при отмене не продолжаем
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        // готовую сцену только открываем не перезаписывая пользовательские правки
        if (File.Exists(Main)) { EditorSceneManager.OpenScene(Main); return; }
        // создаем папку если она отсутствует
        Directory.CreateDirectory("Assets/Practice5/Scenes");
        // обновляем assetdatabase чтобы unity увидела папку
        AssetDatabase.Refresh();
        // копируем subscene практики 4 как новый asset со своим guid проверяем успех
        if (!AssetDatabase.CopyAsset("Assets/Practice4/Scenes/Practice4SubScene.unity", Sub))
            // при неуспехе явно прекращаем создание с понятной ошибкой
            throw new System.InvalidOperationException("Cannot copy practice 4 subscene");
        // копируем основную сцену отдельно от оригинала
        if (!AssetDatabase.CopyAsset("Assets/Practice4/Scenes/Practice4Scene.unity", Main))
            // не продолжаем при ошибке копирования основной сцены
            throw new System.InvalidOperationException("Cannot copy practice 4 scene");
        // открываем новую subscene для добавления объекта обмена
        var sub = EditorSceneManager.OpenScene(Sub);
        // создаем единственный gameobject с authoring команд в этой subscene
        new GameObject("Practice 5 - UI commands singleton").AddComponent<Practice5Authoring>();
        // сохраняем добавленный объект в копии subscene
        EditorSceneManager.SaveScene(sub);
        // открываем новую основную сцену вместо subscene
        var main = EditorSceneManager.OpenScene(Main);
        // проходим по корням чтобы найти ссылки subscene и старые ui даже при вложенной структуре
        foreach (var root in main.GetRootGameObjects())
        {
            // true включает поиск на неактивных дочерних объектах
            foreach (var link in root.GetComponentsInChildren<SubScene>(true))
            {
                // перенаправляем subscene компонент на новую копию а не исходную практику 4
                link.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(Sub);
                // делаем имя ссылки соответствующим пятой практике
                link.gameObject.name = "Practice5SubScene";
            }
            // удаляем старую панель только в копии сцены destroyimmediate применяется в редакторе а не к ecs entity
            foreach (var ui in root.GetComponentsInChildren<Pr_4UI>(true)) Object.DestroyImmediate(ui);
            // удаляем старый debug интерфейс если он присутствует
            foreach (var ui in root.GetComponentsInChildren<VisualDebugUI>(true)) Object.DestroyImmediate(ui);
            // удаляем панель волн если она присутствует чтобы не перекрывала новые кнопки
            foreach (var ui in root.GetComponentsInChildren<Practice2DebugUI>(true)) Object.DestroyImmediate(ui);
        }
        // создаем отдельный обычный gameobject с новым monobehaviour интерфейса
        new GameObject("Practice 5 - two buttons").AddComponent<Practice5UI>();
        // сохраняем новую основную сцену
        EditorSceneManager.SaveScene(main);
        // сохраняем измененные assets
        AssetDatabase.SaveAssets();
        // выводим диагностическое сообщение об успешной подготовке
        Debug.Log("PRACTICE5_SCENE_CREATED " + Main);
    }
}
