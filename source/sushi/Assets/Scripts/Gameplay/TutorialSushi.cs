using UnityEngine;
using UnityEngine.Serialization;
using Valve.VR.InteractionSystem;
using TMPro;

/// <summary>
/// タイトルとリザルトで、寿司を掴んでページを送る・戻る・終了する。
/// </summary>
[RequireComponent(typeof(Interactable))]
public class TutorialSushi : MonoBehaviour
{
    public enum ActionType
    {
        Next,
        Back,
        Quit
    }

    [Header("設定")]
    [Tooltip("この寿司の機能を選択")]
    public ActionType actionType = ActionType.Next;

    [Header("音声")]
    [Tooltip("掴んだ/押したときの効果音")]
    public AudioClip grabSound;

    [Header("参照")]
    [Tooltip("進む・戻るを伝える先（IPageNavigatorを実装したコンポーネント）")]
    [FormerlySerializedAs("genericTarget")]
    public MonoBehaviour pageTarget;

    [Tooltip("終了を伝える先")]
    public TitleManager titleManager;

    [Tooltip("表示テキスト（3D Text または TextMeshPro）")]
    public TextMesh textMesh;
    public TextMeshPro textMeshPro;

    private Interactable interactable;

    void Awake()
    {
        interactable = GetComponent<Interactable>();
    }

    void Start()
    {
        UpdateTextBasedOnAction();
    }

    // 近くに手を置いただけでページが切り替わらないよう、握り始めだけを受け付ける。
    void Update()
    {
        if (interactable != null && interactable.hoveringHand != null)
        {
            Hand hand = interactable.hoveringHand;
            GrabTypes startingGrabType = hand.GetGrabStarting();

            if (startingGrabType != GrabTypes.None)
            {
                OnInteract();
            }
        }
    }

    private void OnInteract()
    {
        if (grabSound != null)
        {
            AudioSource.PlayClipAtPoint(grabSound, transform.position);
        }

        switch (actionType)
        {
            case ActionType.Next:
                pageTarget.GetComponent<IPageNavigator>().NextPage();
                break;
            case ActionType.Back:
                pageTarget.GetComponent<IPageNavigator>().PreviousPage();
                break;
            case ActionType.Quit:
                titleManager.ExitGame();
                break;
        }
    }

    private void UpdateTextBasedOnAction()
    {
        switch (actionType)
        {
            case ActionType.Next:
                UpdateText("次へ");
                break;
            case ActionType.Back:
                UpdateText("戻る");
                break;
            case ActionType.Quit:
                UpdateText("終了");
                break;
        }
    }

    public void UpdateText(string newText)
    {
        if (textMesh != null)
        {
            textMesh.text = newText;
        }
        
        if (textMeshPro != null)
        {
            textMeshPro.text = newText;
        }
    }
}
