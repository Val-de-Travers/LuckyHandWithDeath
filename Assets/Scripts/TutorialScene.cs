using UnityEngine;

// Point unique pour savoir si la partie en cours est le TUTORIEL.
//
// Le tutoriel ne vit plus dans une scène à part : le TutorialManager est posé dans la scène
// de jeu (SampleScene) et ne s'active que si le tutoriel a été demandé (bouton Tutorial du
// menu). Ainsi toute évolution de la scène de jeu profite automatiquement au tutoriel.
//
// Certains panneaux (inventaire, tooltip d'artefact) reçoivent un ordre d'affichage très
// élevé UNIQUEMENT pour passer au-dessus du voile du tutoriel (5000+) : ils lisent IsActive.
public static class TutorialScene
{
    /// <summary>Posé par le menu juste avant de charger la scène de jeu.</summary>
    public static bool Requested;

    /// <summary>Vrai quand la partie en cours est le tutoriel.</summary>
    public static bool IsActive => Requested;

    // Remet le drapeau à zéro à chaque entrée en Play (utile si le rechargement de domaine
    // est désactivé dans l'éditeur : un tuto précédent ne doit pas "fuiter" sur une partie).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay() => Requested = false;
}
