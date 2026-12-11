using System.Collections.Generic;
using UnityEngine;

// ============================ ÉCLAIRAGE DU MENU 3D ============================
// Les lampes viennent de Blender avec leurs watts ; l'outil Tools/Menu 3D les convertit en
// intensités Unity équivalentes et les range ici avec leur valeur de base. Ce composant ne fait
// ensuite qu'une chose : appliquer un réglage d'exposition GLOBAL (en EV, comme dans Blender) à
// toutes les lampes à la fois, sans casser leurs rapports entre elles.
//
//   exposureEV  0  → intensités converties telles quelles
//              -1  → moitié moins de lumière partout
//              +1  → deux fois plus
//
// Réglable dans l'éditeur sans lancer le jeu (ExecuteAlways). Pour retoucher UNE lampe en
// particulier, modifie son « Base Intensity » dans la liste, pas l'intensité sur la Light
// (elle serait réécrite au prochain changement d'exposition).
// ==============================================================================

[ExecuteAlways]
[DisallowMultipleComponent]
public class Menu3DLighting : MonoBehaviour
{
    [System.Serializable]
    public class Entry
    {
        public Light light;
        [Tooltip("Ce que valait la lampe dans Blender (à titre indicatif).")]
        public string source;
        [Tooltip("Intensité Unity à exposition 0. Modifie celle-ci, pas celle de la Light.")]
        [Min(0f)] public float baseIntensity = 1f;
    }

    [Tooltip("Exposition globale, en EV : chaque +1 double la lumière de toutes les lampes.")]
    [Range(-6f, 6f)] public float exposureEV = 0f;
    public List<Entry> lights = new List<Entry>();

    void OnEnable() => Apply();
    void OnValidate() => Apply();

    public void Apply()
    {
        float k = Mathf.Pow(2f, exposureEV);
        foreach (var e in lights)
        {
            if (e == null || !e.light) continue;
            float v = e.baseIntensity * k;
            if (Mathf.Approximately(e.light.intensity, v)) continue;
            e.light.intensity = v;
#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(e.light);
#endif
        }
    }

    /// <summary>Enregistre une lampe avec son intensité de base (utilisé par l'outil d'installation).</summary>
    public void Register(Light light, float baseIntensity, string source)
    {
        var e = lights.Find(x => x.light == light);
        if (e == null) { e = new Entry { light = light }; lights.Add(e); }
        e.baseIntensity = baseIntensity;
        e.source = source;
    }
}
