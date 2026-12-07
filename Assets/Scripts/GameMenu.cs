using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

/// <summary>First scene of the player. Loads <c>-gmScene</c> if given, else lists the scenes.</summary>
[RequireComponent(typeof(UIDocument))]
public sealed class GameMenu : MonoBehaviour
{
    public string[] Titles = new string[0];

    void Start()
    {
        Application.runInBackground = true;
        string scene = GameCli.Value("-gmScene");
        if (!string.IsNullOrEmpty(scene)) SceneManager.LoadScene(scene);
    }

    void OnEnable()
    {
        var list = GetComponent<UIDocument>().rootVisualElement.Q("list");
        for (int i = 0; i < GameDirector.SceneOrder.Length; i++)
        {
            string scene = GameDirector.SceneOrder[i];
            string label = i < Titles.Length ? Titles[i] : scene;
            list.Add(new Button(() => SceneManager.LoadScene(scene)) { text = label });
        }
    }
}
