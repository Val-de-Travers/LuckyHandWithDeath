using System;
using UnityEngine;
using System.Linq;
using System.Collections.Generic;

public class SurpriseDieEffect : IArtifactEffect
{
    public bool IsUsableNow(GameManager gm, out string reason)
    {
        reason = null;
        if (gm == null || !gm.CanUseRerollTurnNow()) { reason = "Utilisable après un jet."; return false; }
        return true;
    }

    public void BeginUse(GameManager gm, Action onConsumed)
    {
        gm.StartCoroutine(Use(gm, onConsumed));
    }

    private System.Collections.IEnumerator Use(GameManager gm, Action done)
    {
        // -> roll immédiat
        // -> autoBankSingles: true (ajoute 5/10/10 tout de suite)
        // -> ephemeral: false (on ne détruit pas si marquant)
        // -> lingerIfBanked: true (reste visible jusqu’à ROLL/NEXT, mais retiré du pool)
        // -> canCauseWimpout: false (ne déclenche jamais un wimpout “artefact”)
        yield return gm.StartCoroutine(
            gm.Artifact_RollAddDieNow(
                forcedFace: null,
                autoBankSingles: true,
                ephemeral: false,
                bonusIfFlash: false,
                bonusFlashTarget: DieFace.Ten,
                lingerIfBanked: true,
                canCauseWimpout: false
            )
        );
        done?.Invoke();
    }
}


// Mystérieux colis : ajoute un artefact aléatoire dans l'inventaire du joueur.
public class MysteryParcelEffect : IArtifactEffect
{
    public bool IsUsableNow(GameManager gm, out string reason)
    {
        reason = null;
        if (gm == null) { reason = "Contexte manquant."; return false; }
        if (!gm.IsPlayersTurn) { reason = "Utilisable uniquement durant votre tour."; return false; }
        return true;
    }

    public void BeginUse(GameManager gm, Action onConsumed)
    {
        // On se retire d'abord (libère une place), PUIS on ajoute l'artefact tiré au sort.
        onConsumed?.Invoke();
        gm.Artifact_AddRandomToInventory();
    }
}

// Cadeau royal (légendaire) : ajoute un artefact epic ou légendaire dans l'inventaire du joueur.
public class RoyalGiftEffect : IArtifactEffect
{
    public bool IsUsableNow(GameManager gm, out string reason)
    {
        reason = null;
        if (gm == null) { reason = "Contexte manquant."; return false; }
        if (!gm.IsPlayersTurn) { reason = "Utilisable uniquement durant votre tour."; return false; }
        return true;
    }

    public void BeginUse(GameManager gm, Action onConsumed)
    {
        onConsumed?.Invoke(); // on se retire d'abord (libère une place)
        gm.Artifact_AddRandomEpicOrLegendaryToInventory();
    }
}

// Sacrifice humain : sacrifie un artefact aléatoire de l'inventaire pour créer un flash de 10.
public class HumanSacrificeEffect : IArtifactEffect
{
    public bool IsUsableNow(GameManager gm, out string reason)
    {
        reason = null;
        if (gm == null) { reason = "Contexte manquant."; return false; }
        if (!gm.CanCreateTenFlashNow())
        { reason = "Sacrifice humain : impossible de créer un brelan maintenant (il faut 3 dés libres)."; return false; }
        // Il faut CE colis + au moins un AUTRE artefact à sacrifier.
        if (gm.playerInventory == null || gm.playerInventory.Count < 2)
        { reason = "Sacrifice humain : il faut un autre artefact à sacrifier."; return false; }
        return true;
    }

    public void BeginUse(GameManager gm, Action onConsumed)
    {
        // On se retire d'abord : tout ce qui reste dans l'inventaire est « un autre » artefact.
        onConsumed?.Invoke();
        gm.Artifact_SacrificeRandomArtifact(); // retire une victime au hasard
        gm.Artifact_CreateTenFlash();          // puis matérialise le FLASH de 10
    }
}

public class BottleSunEffect : IArtifactEffect
{
    public bool IsUsableNow(GameManager gm, out string reason)
    {
        reason = null;
        if (gm == null || !gm.CanUseRerollTurnNow()) { reason = "Utilisable après un jet."; return false; }
        return true;
    }

    public void BeginUse(GameManager gm, Action onConsumed)
    {
        gm.StartCoroutine(Use(gm, onConsumed));
    }

    private System.Collections.IEnumerator Use(GameManager gm, Action done)
    {
        // forcedFace=Sun, autoBankSingles=true (ajoute 10 tout de suite), ephemeral=true (disparaît de suite)
        yield return gm.StartCoroutine(
            gm.Artifact_RollAddDieNow(
                forcedFace: DieFace.Sun,
                autoBankSingles: true,     // +10 immédiat
                ephemeral: false,          // on ne détruit pas tout de suite
                bonusIfFlash: false,
                bonusFlashTarget: DieFace.Ten,
                lingerIfBanked: true,      // ← reste visible jusqu’à ROLL/NEXT, mais retiré du pool
                canCauseWimpout: false
            )
        );
        done?.Invoke();
    }
}


public class LoveFilterEffect : IArtifactEffect
{
    static int Rank(DieFace f) => f switch
    {
        DieFace.Two => 0, DieFace.Three => 1, DieFace.Four => 2,
        DieFace.Five => 3, DieFace.Six => 4, DieFace.Ten => 5, DieFace.Sun => 5,
        _ => 5
    };
    static DieFace Normalize(DieFace f) => (f == DieFace.Sun) ? DieFace.Ten : f;

    static string FaceLabel(DieFace f) => f switch
    {
        DieFace.Two => "2", DieFace.Three => "3", DieFace.Four => "4", DieFace.Five => "5",
        DieFace.Six => "6", DieFace.Ten => "10", DieFace.Sun => "SOLEIL", _ => f.ToString()
    };

    // Ce que produirait le filtre, calculé SANS rien toucher. C'est la même fonction qui
    // autorise l'artefact (IsUsableNow) et qui l'applique (Use) : les deux ne peuvent donc plus
    // diverger — auparavant l'artefact s'activait, ne marquait rien, et était consommé.
    struct Outcome
    {
        public bool valid;          // au moins un dé candidat
        public DieFace weakest;     // face copiée par le dé d'ajout
        public List<int> flashMates;// les 2 dés qui complètent le flash avec le dé d'ajout (sinon null)
        public int singlePts;       // points d'un single (5 ou 10) si pas de flash
        public bool Scores => flashMates != null || singlePts > 0;
    }

    static Outcome Predict(GameManager gm, DieView addedDie)
    {
        var o = new Outcome();
        if (gm?.dice == null) return o;

        // Candidats = dés NON verrouillés du board, HORS dé d'ajout
        // (les dés verrouillés ne peuvent pas participer à un flash,
        //  et le dé d'ajout a une face interne factice)
        var candidates = Enumerable.Range(0, gm.dice.Count)
            .Where(i => gm.dice[i] != null && gm.dice[i] != addedDie && !gm.dice[i].isLocked)
            .ToList();
        if (candidates.Count == 0) return o;
        o.valid = true;

        // Face la plus FAIBLE posée parmi les candidats (SUN compté comme 10)
        bool any = false;
        foreach (var i in candidates)
        {
            var f = Normalize(gm.dice[i].GetFace());
            if (!any || Rank(f) < Rank(o.weakest)) { o.weakest = f; any = true; }
        }

        // FLASH : (a) dé d'ajout + 2 dés de la même face
        //         (b) dé d'ajout + 1 dé de la même face + 1 SUN (le SUN complète la paire)
        var same = candidates.Where(i => gm.dice[i].GetFace() == o.weakest).ToList();
        var suns = candidates.Where(i => gm.dice[i].GetFace() == DieFace.Sun).ToList();
        if (same.Count >= 2) o.flashMates = new List<int> { same[0], same[1] };
        else if (same.Count == 1 && suns.Count > 0) o.flashMates = new List<int> { same[0], suns[0] };

        // Sinon, un single : seuls 5 et 10 marquent seuls.
        if (o.flashMates == null)
            o.singlePts = (o.weakest == DieFace.Five) ? 5 : (o.weakest == DieFace.Ten ? 10 : 0);
        return o;
    }

    public bool IsUsableNow(GameManager gm, out string reason)
    {
        reason = null;
        if (gm == null || !gm.CanUseRerollTurnNow()) { reason = "Utilisable après un jet."; return false; }
        if (gm.dice == null || gm.dice.All(d => d == null)) { reason = "Aucun dé sur la table."; return false; }

        // Refusé si le dé copié ne crée AUCUNE combinaison qui marque : l'artefact reste alors
        // dans l'inventaire au lieu d'être gâché.
        var o = Predict(gm, gm.currentAddedDie);
        if (!o.valid) { reason = "Filtre d’amour : aucun dé disponible sur le board."; return false; }
        if (!o.Scores)
        {
            reason = $"Filtre d’amour : copier le dé le plus faible ({FaceLabel(o.weakest)}) ne crée " +
                     "aucune combinaison qui marque des points.";
            return false;
        }
        return true;
    }

    public void BeginUse(GameManager gm, Action onConsumed)
    {
        gm.StartCoroutine(Use(gm, onConsumed));
    }

    private System.Collections.IEnumerator Use(GameManager gm, System.Action done)
    {
        // ⚠️ Après un jet perdu (wimpout), le tour est en WaitEnd : la seule issue est CONTINUE.
        // Créer le dé d'ajout repasse la phase en Normal pour « redonner la main » ; si le
        // filtre ne marque finalement rien, il FAUT rétablir WaitEnd, sinon le joueur pouvait
        // relancer des dés qui venaient de faire wimpout.
        bool wasWaitEnd = gm.Artifacts_IsPlayerWaitEnd;

        // 1) S’assurer qu’on a un dé d’ajout présent (intégré au pool, affiché où tu veux)
        if (gm.currentAddedDie == null)
            yield return gm.StartCoroutine(gm.Artifact_AddSurpriseDie());

        var add = gm.currentAddedDie;
        if (!add) { done?.Invoke(); yield break; }

        int addIdx = gm.dice.IndexOf(add);

        // 2-3) Même calcul que celui qui a autorisé l'artefact.
        var o = Predict(gm, add);

        if (!o.valid || !o.Scores)
        {
            // Filet : IsUsableNow l'empêche déjà. On annule proprement, sans rendre la main.
            gm.Artifacts_RemoveAddedDie(add);
            if (wasWaitEnd) gm.Artifacts_RestorePlayerWaitEnd();
            gm.hintBanner?.Show(!o.valid ? "Filtre d’amour : aucun dé disponible sur le board."
                                         : "Filtre d’amour : aucune combinaison immédiate.");
            gm.Artifacts_RefreshUI();
            done?.Invoke();
            yield break;
        }

        DieFace weakest = o.weakest;

        // 4) Appliquer IMMÉDIATEMENT la face au dé d’ajout
        add.SetFace(weakest);

        // 5) FLASH immédiat si la face copiée complète une paire (ou un chiffre + SUN)
        List<int> triple = o.flashMates != null
            ? new List<int> { addIdx, o.flashMates[0], o.flashMates[1] }
            : null;

        if (triple != null)
        {
            // FLASH immédiat : lock + points + Clause (et +25 bonus Filtre)
            gm.Artifacts_CreateFlashFromIndices(triple, weakest);
            // +30 % sur le score FINAL du tour (appliqué à la banque, cumulable avec les autres mods).
            gm.Artifacts_ActivateLoveFilterBankBonus(0.30f);

            // Le dé d’ajout fait partie du flash (verrouillé) → on NE le retire pas maintenant.
            gm.Artifacts_RefreshUI();
            done?.Invoke();
            yield break;
        }

        // 6) Pas de flash → single (5 ou 10), garanti par Predict : crédite et retire le dé d'ajout
        int singlePts = o.singlePts;
        gm.Artifacts_AddTurnBonus(singlePts, $"Filtre d’amour : +{singlePts} points.");
        gm.Artifacts_RemoveAddedDie(add);
        gm.Artifacts_SetPhaseNormalIfWaitEnd();
        gm.Artifacts_RefreshUI();
        done?.Invoke();
    }

}

