using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheMountaineer;

internal sealed class EndingPrompt : Minigame
{
    internal static bool Open => MinigameBase.main && game.currentMinigame is EndingPrompt;
    private RectTransform panel = null!;
    private readonly Action<EndingPrompt> build;
    private readonly bool cursor = Cursor.visible;
    private Action? tick;
    private EndingPrompt(Action<EndingPrompt> setup)
    {
        build=setup;
        if (TeamDsl.Enabled && TogetherBridge.IsRunning) StartLocal(game, this, null);
        else game.StartMinigame(this,null);
        game.guideText.text="";
    }
    public override bool CanExit() => false;
    public override bool NeedsItem() => false;
    public override HandSpriteType HandType() => default;
    public override string GuideLocaleString() => "layer";
    public override void Start()
    {
        game.handTransform.gameObject.SetActive(false);
        Cursor.visible=true;
        game.exitTip.SetActive(false);
        foreach(var tip in game.textBackgrounds)tip.SetActive(false);
        game.itemText.text="";
        game.minigameScreen.anchoredPosition=Vector2.zero;
        panel=Box(game.minigameScreen,0,0,620,340,Color.clear);
        panel.SetAsLastSibling();
        game.spawnedMiniGame=panel;
        build(this);
    }
    public override void Update(List<RaycastResult> uiCasts)
    {
        Cursor.visible=true;
        if (!PauseHandler.paused) tick?.Invoke();
    }
    internal static void Install(HarmonyLib.Harmony harmony)
    {
        foreach(var name in new[]{"ActiveMinigameUpdate","UpdateHandSprite","EndMinigame"})
            PatchSet.Add(harmony,PatchSet.Method(typeof(MinigameBase),name),typeof(EndingPrompt),
                name=="EndMinigame"?nameof(Restore):name=="UpdateHandSprite"?nameof(UseHand):nameof(MouseFrame),"prefix");
    }
    private static bool UseHand()=>!Open;
    private static bool MouseFrame(MinigameBase __instance)
    {
        if(__instance.currentMinigame is not EndingPrompt prompt)return true;
        if(!PlayerCamera.main.body.conscious){Close();return false;}
        Cursor.visible=true;
        if(!PauseHandler.paused)prompt.tick?.Invoke();
        return false;
    }
    private static void Restore(MinigameBase __instance)
    {
        if(__instance.currentMinigame is not EndingPrompt prompt)return;
        if(EventSystem.current && EventSystem.current.currentSelectedGameObject &&
            EventSystem.current.currentSelectedGameObject.transform.IsChildOf(prompt.panel))EventSystem.current.SetSelectedGameObject(null);
        __instance.handTransform.gameObject.SetActive(true);
        __instance.minigameScreen.anchoredPosition=Vector2.down*1200;
        Cursor.visible=prompt.cursor;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static void StartLocal(MinigameBase instance, Minigame prompt, Item? item) => throw new NotSupportedException();
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static void EndLocal(MinigameBase instance) => throw new NotSupportedException();

    internal static void Close()
    {
        if (!TeamDsl.Enabled || !TogetherBridge.IsRunning) { game.EndMinigame(); return; }
        Restore(game);
        EndLocal(game);
    }
    private static RectTransform Box(Transform parent,float x,float y,float w,float h,Color color)
    {
        var rect=(RectTransform)new GameObject("Frame",typeof(RectTransform),typeof(Image)).transform;
        rect.SetParent(parent,false);
        rect.sizeDelta=new Vector2(w,h);
        rect.anchoredPosition=new Vector2(x,y);
        rect.GetComponent<Image>().color=color;
        return rect;
    }
    internal static TextMeshProUGUI Text(Transform parent,string value,float y,float size=36)
    {
        var t=UnityEngine.Object.Instantiate(game.guideText,parent,false);
        t.gameObject.SetActive(true);
        t.rectTransform.anchorMin=Vector2.zero;
        t.rectTransform.anchorMax=Vector2.one;
        t.rectTransform.pivot=Vector2.one*.5f;
        t.rectTransform.sizeDelta=new Vector2(-12,0);
        t.rectTransform.anchoredPosition=new Vector2(0,y);
        t.alignment=TextAlignmentOptions.Center;
        t.raycastTarget=false;
        t.enableAutoSizing=false;
        t.richText=false;
        t.fontSize=size;
        t.text=value;
        t.color=Color.white;
        return t;
    }
    private void Button(string key,float x,float y,Action click)
    {
        var r=Box(panel,x,y,208,66,Color.white);
        r.name=key;
        var skin=r.GetComponent<Image>();
        skin.sprite=EndingRoom.Current!.ButtonFrame;
        skin.type=Image.Type.Sliced;
        skin.pixelsPerUnitMultiplier=.5f;
        Text(r,StoryText.Get(key),0,31);
        var b=r.gameObject.AddComponent<Button>();
        b.targetGraphic=skin;
        var colors=b.colors;
        colors.normalColor=new Color(.82f,.82f,.82f);
        colors.highlightedColor=Color.white;
        colors.pressedColor=new Color(.55f,.55f,.55f);
        b.colors=colors;
        b.navigation=new Navigation { mode=Navigation.Mode.None };
        b.onClick.AddListener(()=> { if (!PauseHandler.paused) click(); });
    }
    internal static void AskName(Action<string> done) => _=new EndingPrompt(p=>
    {
        Text(p.panel,StoryText.Get("name"),100);
        var field=Box(p.panel,0,0,456,74,Color.white);
        var border=field.GetComponent<Image>();
        border.sprite=EndingRoom.Current!.ButtonFrame;
        border.type=Image.Type.Sliced;
        border.pixelsPerUnitMultiplier=.5f;
        var label=Text(field,"",0);
        var input=field.gameObject.AddComponent<TMP_InputField>();
        input.textViewport=field;
        input.textComponent=label;
        input.characterLimit=6;
        input.richText=false;
        input.lineType=TMP_InputField.LineType.SingleLine;
        input.ActivateInputField();
        p.Button("confirm",0,-104,()=>
        {
            string name=input.text.Trim();
            if (name.Length==0 || Input.compositionString.Length!=0) { input.ActivateInputField(); return; }
            Close(); done(name);
        });
    });
    internal static void Choice(Action<bool> done) => _=new EndingPrompt(p=>
    {
        p.panel.sizeDelta=new Vector2(588,180);
        p.Button("reject",-133,0,()=> { Close(); done(false); });
        p.Button("accept",133,0,()=> { Close(); done(true); });
    });
    internal static bool ReadingNews => Open && game.spawnedMiniGame && game.spawnedMiniGame.GetComponent<EndingNews>();
    internal static void News() => _=new EndingPrompt(p=>
    {
        var news=p.panel.gameObject.AddComponent<EndingNews>();
        news.Open(Close);
        p.tick=news.Tick;
    });
}
