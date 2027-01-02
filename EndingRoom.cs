using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;

namespace TheMountaineer;

internal sealed partial class EndingRoom : MonoBehaviour
{
    internal const int Handoff=1664;
    private const int LightX=Handoff+516;
    private const int EndX=2304;
    internal static EndingRoom? Current { get; private set; }
    internal static bool Active => Current != null;
    internal static bool InEpilogue => Current is { leaving: true };
    private Body body = null!;
    private PlayerCamera player = null!;
    private TextMeshPro speech = null!;
    private EndingGlass pane = null!;
    internal UsableObject Terminal { get; private set; } = null!;
    internal bool AwakeFully { get; private set; }
    internal Sprite ButtonFrame { get; private set; }=null!;
    private readonly List<Object> assets = new();
    private AudioSource voice = null!, relay = null!;
    internal AudioSource LaunchSound = null!, EnterEntry = null!, ExitEntry = null!, SelectPlanet = null!, CloseTerminal = null!;
    private Transform first = null!, second = null!;
    internal bool Lit, Accepted, Interrupted, Released;
    private bool started, items, eligible, leaving;
    private float previousX, movement;
    internal string Name = "";
    internal Vector3 At(float x, float y) => transform.position + new Vector3(x/8, (240-y)/8, 0);


    private readonly Dictionary<string,Texture2D> textures = new();
    internal Texture2D Art(string id)
    {
        if (textures.TryGetValue(id, out var cached)) return cached;
        using var input = typeof(EndingRoom).Assembly.GetManifestResourceStream("Ending." + id + ".png")!;
        using var bytes = new MemoryStream();
        input.CopyTo(bytes);
        var texture = new Texture2D(2,2) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        texture.LoadImage(bytes.ToArray());
        assets.Add(texture);
        textures.Add(id,texture);
        return texture;
    }

    private Sprite Slice(Texture2D image, Rect rect)
    {
        var sprite = Sprite.Create(image, rect, Vector2.one*.5f, 8, 0, SpriteMeshType.FullRect);
        assets.Add(sprite);
        return sprite;
    }

    private SpriteRenderer Draw(Sprite sprite, float x, float y, int order)
    {
        var r = new GameObject("Panel").AddComponent<SpriteRenderer>();
        r.transform.SetParent(transform, false);
        r.transform.position = At(x,y);
        r.sprite = sprite;
        r.sortingOrder = order;
        return r;
    }



    private AudioSource Sound(string file)
    {
        var source = gameObject.AddComponent<AudioSource>();
        source.clip = ExternalAudioLoader.TryLoadWav("Ending/"+file+".wav");
        if (source.clip) assets.Add(source.clip!);
        return source;
    }

    internal TextMeshProUGUI NewsMetrics { get; private set; } = null!;

    private IEnumerator PrepareNews()
    {
        NewsMetrics = EndingPrompt.Text(transform, "", 0, 32);
        NewsMetrics.fontStyle = FontStyles.Normal;
        NewsMetrics.enableWordWrapping = false;
        NewsMetrics.characterSpacing = 0;
        NewsMetrics.margin = Vector4.zero;
        NewsMetrics.gameObject.SetActive(false);
        double start = Time.realtimeSinceStartupAsDouble;
        foreach (char c in string.Concat(StoryText.News).Distinct())
        {
            NewsMetrics.GetPreferredValues(c.ToString());
            if (Time.realtimeSinceStartupAsDouble - start < .0015) continue;
            yield return null;
            start = Time.realtimeSinceStartupAsDouble;
        }
    }

    private void Build(PlayerCamera camera)
    {
        player = camera;
        DslSequence.SilencePlayerTalker(camera);
        body = player.body;
        var button=Art("button");
        ButtonFrame=Sprite.Create(button,new Rect(0,0,32,32),Vector2.one*.5f,100,0,SpriteMeshType.FullRect,Vector4.one*4);
        assets.Add(ButtonFrame);
        var steel=AssembleFacility();
        var terminal=Instantiate(Resources.Load<GameObject>("terminal"),At(202,220),Quaternion.identity,transform);
        if (TogetherBridge.IsRunning) TeamEnding.KeepTerminalLocal(terminal);
        var building=terminal.GetComponent<BuildingEntity>();
        building.indestructible=building.skipDescriptionSet=true;
        building.description=string.Empty;
        var use=Terminal=terminal.GetComponent<UsableObject>();
        use.didLangString=true;
        use.toggleString=StoryText.Get("terminalUse");
        use.rangeMultiplier=.6f;
        var window=new Texture2D(176,96,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};
        assets.Add(window);
        pane=new EndingGlass(window,steel,reflectedFixtures);
        Draw(Slice(window,new Rect(0,0,176,96)),656,176,-345);
        first = Door(264,48); second = Door(856,56);
        var light = Resources.Load<GameObject>("Special/EndLab").transform.Find("DOSPAWN/EndLight");
        var exit=Instantiate(light,At(LightX,212),Quaternion.Euler(0,0,90),transform);
        var beam=exit.GetComponent<UnityEngine.Rendering.Universal.Light2D>();
        beam.volumeIntensityEnabled=false;
        beam.pointLightOuterRadius=(LightX-864)/8f;
        beam.pointLightInnerRadius=(LightX-1990)/8f;
        beam.pointLightOuterAngle=3.6f;
        beam.pointLightInnerAngle=3f;
        beam.volumeIntensity=0;
        beam.intensity=1.2f;
        exit.gameObject.SetActive(true);
        ExitScattering(beam);
        voice = Sound("speak"); relay = Sound("light-switch");
        LaunchSound = Sound("terminal_launch");
        EnterEntry = Sound("terminal_enter_entry");
        ExitEntry = Sound("terminal_exit_entry");
        SelectPlanet = Sound("terminal_select_planet");
        CloseTerminal = Sound("terminal_close");
        StartCoroutine(PrepareNews());
        speech = Instantiate(body.talker.text,transform);
        speech.renderer.forceRenderingOff = false;
        speech.renderer.enabled = true;
        speech.gameObject.SetActive(true);
        speech.text = "";
        speech.richText = false;
        speech.color = new Color32(77,222,255,255);
        speech.alignment = TextAlignmentOptions.Bottom;
        speech.rectTransform.pivot = new Vector2(.5f,0);
        speech.sortingOrder = 100;
        if (!TogetherBridge.IsRunning || body.alive) SettleOnBed();
        else
        {
            player.blackAmount = 0;
            Destroy(blackout!.gameObject);
            TeamLife.Spectate();
        }
    }
    private void LateUpdate()
    {
        if (Disconnect.Active) return;
        if (Ready && TogetherBridge.IsRunning && !leaving)
        {
            SyncDoors();
            UpdateBedPrivacy();
        }
        UpdateArrivalSound();
        if (Ready) UpdateMusic();
        Reveal();
        if (!Ready) return;
        Illuminate();
        if (leaving) return;
        if (TogetherBridge.IsRunning && TeamEnding.InEpilogue)
        {
            leaving = true;
            StopAllCoroutines();
            if (PauseHandler.paused) PauseHandler.TogglePause();
            if (EndingPrompt.Open) EndingPrompt.Close();
            speech.text = string.Empty;
            if (!body.alive) { TeamEnding.Finish(); return; }
            if (!Released)
            {
                Accepted = false;
                var id = new StringInfo(TeamEnding.LocalName());
                Name = id.SubstringByTextElements(0, Mathf.Min(6, id.LengthInTextElements));
            }
            if (blackout) Destroy(blackout!.gameObject);
            StartCoroutine(Epilogue());
            return;
        }
        if (PauseHandler.paused) return;
        AwakeFully |= body.consciousness>=100;
        float x=(body.transform.position.x-transform.position.x)*8;
        Vector3 delta=(player.transform.position-At(656,220))*8;
        Vector2 eye=new Vector2(delta.x,-delta.y);
        var lens=Camera.main;
        float halfHeight=lens.orthographicSize*8;
        if(Mathf.Abs(eye.x)<=halfHeight*lens.aspect+89 && Mathf.Abs(eye.y-44)<=halfHeight+49)
            pane.Render(eye,Lit);
        speech.transform.position=At(656+eye.x*.085f,174+eye.y*.085f)+Vector3.back*2.6f;
        if (Lit && Present)
        {
            if(body.moveDir.sqrMagnitude>0)movement+=Mathf.Abs(x-previousX);
            if(Input.GetKeyDown(KeyBinds.GetBind("jump")))movement+=16;
        }
        previousX=x;
        if (!TogetherBridge.IsRunning) SyncDoors();
        if (!body.conscious || EndingPrompt.Open) return;
        if (!started && Present) { started=true; StartCoroutine(Conversation()); }
        if (!TogetherBridge.IsRunning && Released && x>=Handoff) { leaving=true; StartCoroutine(Epilogue()); }
    }

    private readonly List<Renderer> hiddenPeers = new();
    private readonly HashSet<Body> bedside = new();

    private void UpdateBedPrivacy()
    {
        if (!body.alive || body.conscious)
        {
            if (hiddenPeers.Count != 0) RevealPeers();
            return;
        }
        foreach (var peer in TeamEnding.Bodies())
        {
            if (!peer || peer == body || !bedside.Add(peer)) continue;
            foreach (var renderer in peer.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.forceRenderingOff) continue;
                renderer.forceRenderingOff = true;
                hiddenPeers.Add(renderer);
            }
        }
    }

    private void RevealPeers()
    {
        foreach (var renderer in hiddenPeers)
            if (renderer) renderer.forceRenderingOff = false;
        hiddenPeers.Clear();
        bedside.Clear();
    }

    internal void SyncDoors()
    {
        Sensor(first,TogetherBridge.IsRunning ? TeamEnding.FirstUnlocked : AwakeFully);
        Sensor(second,TogetherBridge.IsRunning ? TeamEnding.SecondUnlocked : Released);
    }

    private void OnDestroy()
    {
        RevealPeers();
        if (torsoMarker) torsoMarker!.forceRenderingOff=false;
        if (ownsVolume) AudioListener.volume = masterVolume;
        Current=null;
        foreach (var asset in assets) Destroy(asset);
    }
}

