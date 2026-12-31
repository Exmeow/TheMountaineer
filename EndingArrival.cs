using System.Linq;
using UnityEngine;

namespace TheMountaineer;

internal sealed partial class EndingRoom
{
    private UnityEngine.UI.Image? blackout;
    internal float BlackoutAlpha => blackout ? blackout!.color.a : 0;

    private float masterVolume, lastGain, wakeSeconds;
    internal float DisconnectVolume => ownsVolume ? masterVolume : AudioListener.volume;
    private bool ownsVolume;

    private void BeginSilence()
    {
        masterVolume = AudioListener.volume;
        ownsVolume = true;
        AudioListener.volume = lastGain = 0;
    }

    private void SetLoudness(float t)
    {
        float loudness = Mathf.SmoothStep(0, 1, t);
        AudioListener.volume = lastGain = masterVolume * loudness * loudness;
    }

    private void UpdateArrivalSound()
    {
        if (!ownsVolume || leaving) return;
        if (!Mathf.Approximately(AudioListener.volume, lastGain)) masterVolume = AudioListener.volume;
        if (Ready && body.conscious && !PauseHandler.paused) wakeSeconds += Time.unscaledDeltaTime;
        SetLoudness(wakeSeconds / 5f);
        if (wakeSeconds >= 5f) ownsVolume = false;
    }
    private void BeginBlackout()
    {
        var go = new GameObject("Facility wake", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.Image));
        go.transform.SetParent(transform,false);
        var canvas=go.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder=short.MaxValue;
        blackout=go.GetComponent<UnityEngine.UI.Image>();
        blackout.raycastTarget=false;
        blackout.color=Color.black;
    }

    private void Reveal()
    {
        if (!blackout || leaving) return;
        blackout!.enabled=!PauseHandler.paused;
        if (!Ready || PauseHandler.paused || !body.conscious) return;
        player.blackAmount=Mathf.MoveTowards(player.blackAmount,0,Time.unscaledDeltaTime/1.2f);
        blackout.color=new Color(0,0,0,Mathf.SmoothStep(0,1,player.blackAmount));
        if(player.blackAmount==0) Destroy(blackout.gameObject);
    }
    private SpriteRenderer? torsoMarker;
    private void SettleOnBed()
    {
        player.dragItem=null;
        player.dragImage.enabled=false;
        player.timeHeldThrow=0;
        EndingCare.Admit(body);
        var marker=body.bodyAnimator.transform.Find("UpTorso/Square");
        if(marker && marker.TryGetComponent<SpriteRenderer>(out var sprite) && !sprite.forceRenderingOff)
        {
            torsoMarker=sprite;
            sprite.forceRenderingOff=true;
        }
        body.Stand(true);
        player.consciousnessVignette.color=Color.clear;
        player.sleepFill.color=player.consciousnessText.color=Color.clear;
        player.consciousnessECG.active=false;
        player.consciousnessECG.GetComponent<UnityEngine.UI.RawImage>().color=Color.clear;
        body.Ragdoll();
        body.shock=0;
        var turn=Quaternion.Euler(0,0,90);
        var centre = body.limbs[(int)Body.LimbNum.UpTorso].transform.position;
        var offsets=body.limbs.Select(l=>turn*(l.transform.position-centre)).ToArray();
        body.transform.position=At(80,207);
        if (TogetherBridge.IsRunning) TeamEnding.PlaceLocalOnBed(body.transform.position);
        for(int i=0;i<body.limbs.Length;i++)
        {
            var limb=body.limbs[i];
            limb.transform.SetPositionAndRotation(body.transform.position+offsets[i],turn*limb.transform.rotation);
            limb.rb.velocity=Vector2.zero;
            limb.rb.angularVelocity=0;
        }
        body.consciousness=0;
        player.transform.position = body.transform.position + Vector3.back*3;
        Physics2D.SyncTransforms();
    }
}
