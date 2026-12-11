using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Relais posé à la demande par ButtonAttentionFX sur chaque bouton d'action :
// indique si le bouton est actuellement maintenu enfoncé (pointeur pressé dessus).
[DisallowMultipleComponent]
public class ButtonPressRelay : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
{
    public bool IsHeld { get; private set; }

    Button _button;

    void Awake() { _button = GetComponent<Button>(); }

    public void OnPointerDown(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left) return;
        IsHeld = _button == null || _button.interactable;
    }

    public void OnPointerUp(PointerEventData e) { IsHeld = false; }
    public void OnPointerExit(PointerEventData e) { IsHeld = false; }
    void OnDisable() { IsHeld = false; }
}
