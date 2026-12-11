using UnityEngine;

// ============================ CAMÉRA UI DU MENU ============================
// Dessine le Canvas 2D (fond « Scene3D » + logo, textes, Options) et applique post-process et
// compositing à l'ensemble. Le Canvas est en « Screen Space – Camera » sur cette caméra, mais celle-ci
// est orthographique, à plat, et cadrée EXACTEMENT sur le rect du Canvas : 1 unité = 1 pixel de
// référence, axes alignés, Canvas centré en (largeur/2, hauteur/2) — c'est-à-dire au même endroit et
// à la même échelle qu'un Canvas Overlay. Dans la Scene view, rien ne change pour composer l'UI.
//
// Le cadrage suit le Canvas à chaque frame (CanvasScaler, changement de résolution).
// ==========================================================================

[ExecuteAlways]
[RequireComponent(typeof(Camera))]
public class Menu3DUiCamera : MonoBehaviour
{
    [Tooltip("Canvas racine du menu (Screen Space – Camera sur cette caméra).")]
    public Canvas canvas;
    [Tooltip("Distance entre la caméra et le plan du Canvas, en unités (= Plane Distance du Canvas).")]
    [Min(1f)] public float planeDistance = 100f;

    Camera cam;

    void OnEnable() { cam = GetComponent<Camera>(); Sync(); }
    void LateUpdate() => Sync();

    /// <summary>Place et cadre la caméra pour que le Canvas occupe tout l'écran, à l'échelle 1 unité = 1 pixel.</summary>
    public void Sync()
    {
        if (!cam) cam = GetComponent<Camera>();
        if (!canvas) return;
        var rect = ((RectTransform)canvas.transform).rect;
        if (rect.height <= 0f) return;

        cam.orthographic = true;
        cam.orthographicSize = rect.height * 0.5f;
        cam.nearClipPlane = 1f;
        cam.farClipPlane = planeDistance * 2f;

        // Le Canvas se place lui-même devant la caméra à Plane Distance ; on met la caméra en retrait
        // du centre « Overlay » (largeur/2, hauteur/2, 0) pour que le Canvas retombe exactement là.
        if (canvas.renderMode == RenderMode.ScreenSpaceCamera)
        {
            if (canvas.worldCamera != cam) canvas.worldCamera = cam;
            if (!Mathf.Approximately(canvas.planeDistance, planeDistance)) canvas.planeDistance = planeDistance;
        }
        var center = new Vector3(rect.width * 0.5f, rect.height * 0.5f, 0f);
        transform.SetPositionAndRotation(center - Vector3.forward * planeDistance, Quaternion.identity);
    }
}
