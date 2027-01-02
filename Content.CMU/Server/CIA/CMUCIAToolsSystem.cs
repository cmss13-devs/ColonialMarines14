using System.Numerics;
using System.Text;
using Content.Server.Administration;
using Content.Server.Radio.EntitySystems;
using Content.Shared.Chat;
using Content.Shared.Radio.Components;
using Content.Shared.Speech;
using Robust.Shared.Utility;
using Content.Shared.Access.Systems;
using Robust.Shared.Player;
using Content.Shared._RMC14.Doors;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.Power;
using Content.Shared._RMC14.Xenonids.Acid;
using Content.Shared.CMU14.CIA;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Mobs.Systems;
using Content.Shared.Paper;
using Content.Shared.Popups;
using Content.Shared.Radio.EntitySystems;
using Content.Shared.Stunnable;
using Content.Shared.Verbs;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.CIA;

public sealed partial class CMUCIAToolsSystem : EntitySystem
{
    [Dependency] private SkillsSystem _skills = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedDoorSystem _doors = default!;
    [Dependency] private CMDoorSystem _buttons = default!;
    [Dependency] private SharedRMCPowerSystem _power = default!;
    [Dependency] private SharedXenoAcidSystem _acid = default!;
    [Dependency] private SharedRadioDeviceSystem _radio = default!;
    [Dependency] private RadioSystem _transmitter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private PaperSystem _paper = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private SharedItemSystem _items = default!;
    [Dependency] private QuickDialogSystem _dialog = default!;
    private string? _codes;

    public override void Initialize()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _codes = null);
        SubscribeLocalEvent<CMUCIABookComponent, MapInitEvent>(OnBook, after: [typeof(PaperSystem)]);
        SubscribeLocalEvent<CMUCIACarbonComponent, GetVerbsEvent<AlternativeVerb>>(OnCopy);
        SubscribeLocalEvent<CMUCIABugComponent, ActivateInWorldEvent>(OnToggle);
        SubscribeLocalEvent<CMUCIABugComponent, ListenEvent>(OnBugListen);
        SubscribeLocalEvent<CMUCIABugComponent, TransformSpeakerNameEvent>(OnBugName);
        SubscribeLocalEvent<CMUCIABugComponent, AfterInteractEvent>(OnDisguise);
        SubscribeLocalEvent<CMUCIABugComponent, GetVerbsEvent<AlternativeVerb>>(OnRestore);
        SubscribeLocalEvent<CMUCIAClothComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<CMUCIAClothComponent, AfterInteractEvent>(OnCloth);
        SubscribeLocalEvent<CMUCIAClothComponent, CMUCIAToolDoAfterEvent>(OnClothDone);
        SubscribeLocalEvent<CMUCIAClothComponent, ComponentShutdown>((uid, cloth, ref _) => Release((uid, cloth)));
        SubscribeLocalEvent<CMUCIATunerComponent, AfterInteractEvent>(OnTune);
        SubscribeLocalEvent<CMUCIATunerComponent, CMUCIAToolDoAfterEvent>(OnTuneDone);
    }

    private bool Trained(EntityUid user) => _skills.HasSkill(user, "RMCSkillAntagonist", 1);

    private void OnBook(Entity<CMUCIABookComponent> ent, ref MapInitEvent args)
    {
        if (_codes == null)
        {
            const string letters = "ΑΒΓΔΕΖΗΘΙΚΛΜΝΞΟΠΡΣΤΥΦΧΨΩ";
            string Word() => $"{letters[_random.Next(letters.Length)]}-{_random.Next(100, 1000)}";
            var text = new StringBuilder(Loc.GetString("cmu-cia-book"));
            for (var i = 1; i <= 10; i++)
                text.Append($"\n{i:00}.  {Word()}    —    {Word()}");
            _codes = text.ToString();
        }
        _paper.SetContent(ent.Owner, _codes);
    }

    private void OnCopy(Entity<CMUCIACarbonComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || ent.Comp.Used || !TryComp<PaperComponent>(ent, out var paper) ||
            string.IsNullOrWhiteSpace(paper.Content))
            return;
        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("cmu-cia-carbon"),
            Act = () =>
            {
                if (ent.Comp.Used || string.IsNullOrWhiteSpace(paper.Content))
                    return;
                ent.Comp.Used = true;
                var copy = SpawnAtPosition("CMPaper", Transform(user).Coordinates);
                _paper.SetContent(copy, paper.Content);
                _paper.CopyStamps(ent.Owner, copy);
                _hands.TryPickupAnyHand(user, copy);
            },
        });
    }

    private void OnToggle(Entity<CMUCIABugComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex || !_access.IsAllowed(args.User, ent.Owner))
            return;
        args.Handled = true;
        var enabled = !Comp<RadioMicrophoneComponent>(ent).Enabled;
        _radio.SetMicrophoneEnabled(ent.Owner, args.User, enabled, true);
        if (enabled)
            ent.Comp.Started = _timing.CurTime;
        else
            PrintTranscript(ent, args.User);
        _popup.PopupEntity(Loc.GetString(enabled ? "cmu-cia-bug-on" : "cmu-cia-bug-off",
            ("mode", ModeName(ent.Comp.Mode))), args.User, args.User);
    }

    private string ModeName(CMUCIABugMode mode) => Loc.GetString(mode switch
    {
        CMUCIABugMode.Record => "cmu-cia-record",
        CMUCIABugMode.Radio => "cmu-cia-radio",
        _ => "cmu-cia-both",
    });

    private void OnBugName(Entity<CMUCIABugComponent> ent, ref TransformSpeakerNameEvent args)
    {
        args.VoiceName = ent.Comp.Label;
    }

    private void OnBugListen(Entity<CMUCIABugComponent> ent, ref ListenEvent args)
    {
        if (args.Source == ent.Owner || HasComp<RadioSpeakerComponent>(args.Source) ||
            HasComp<CMUCIABugComponent>(args.Source) || !Comp<RadioMicrophoneComponent>(ent).Enabled)
            return;
        var voice = new TransformSpeakerNameEvent(args.Source, Name(args.Source));
        RaiseLocalEvent(args.Source, voice);
        var text = $"{voice.VoiceName}: {args.Message}";
        if (ent.Comp.Mode != CMUCIABugMode.Radio)
        {
            var elapsed = _timing.CurTime - ent.Comp.Started;
            ent.Comp.Transcript.Add($"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}  {FormattedMessage.EscapeText(text)}");
        }
        // The transmitter owns the call. A speaker's own radio job, callsign and keys are private.
        if (ent.Comp.Mode != CMUCIABugMode.Record)
            _transmitter.SendRadioMessage(ent.Owner, text, "CMUIntelSection", ent.Owner, language: null);
    }

    private void PrintTranscript(Entity<CMUCIABugComponent> ent, EntityUid user)
    {
        var lines = ent.Comp.Transcript;
        if (lines.Count == 0)
            return;
        var page = 0;
        var content = new StringBuilder();
        void Print()
        {
            var paper = SpawnAtPosition("CMPaper", Transform(user).Coordinates);
            var header = Loc.GetString("cmu-cia-transcript", ("name", ent.Comp.Label), ("page", ++page));
            _meta.SetEntityName(paper, header);
            _paper.SetContent(paper, header + "\n\n" + content);
            _hands.TryPickupAnyHand(user, paper);
            content.Clear();
        }
        foreach (var line in lines)
        {
            if (content.Length > 0 && content.Length + line.Length > 1800)
                Print();
            content.AppendLine(line);
        }
        Print();
        lines.Clear();
    }

    private void OnDisguise(Entity<CMUCIABugComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || !_access.IsAllowed(args.User, ent.Owner) || args.Target is not { } target ||
            target == ent.Owner || Transform(target).Anchored || !TryComp<ItemComponent>(target, out var item) ||
            _items.GetItemSizeWeight(item.Size) > _items.GetItemSizeWeight("Normal") || MetaData(target).EntityPrototype is not { } proto)
            return;
        args.Handled = true;
        ent.Comp.Disguise = proto.ID;
        _items.SetSize(ent, item.Size);
        _meta.SetEntityName(ent, Name(target));
        _meta.SetEntityDescription(ent, proto.Description);
        Dirty(ent);
    }

    private void OnRestore(Entity<CMUCIABugComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || !_access.IsAllowed(args.User, ent.Owner))
            return;
        var user = args.User;
        if (!Comp<RadioMicrophoneComponent>(ent).Enabled)
        {
            foreach (var mode in Enum.GetValues<CMUCIABugMode>())
            {
                args.Verbs.Add(new AlternativeVerb
                {
                    Text = Loc.GetString("cmu-cia-mode", ("mode", ModeName(mode))),
                    Disabled = mode == ent.Comp.Mode,
                    Act = () =>
                    {
                        if (TerminatingOrDeleted(ent.Owner) || Comp<RadioMicrophoneComponent>(ent).Enabled ||
                            !_access.IsAllowed(user, ent.Owner) || !_interaction.InRangeUnobstructed(user, ent.Owner))
                            return;
                        ent.Comp.Mode = mode;
                        _popup.PopupEntity(ModeName(mode), user, user);
                    },
                });
            }
        }
        if (TryComp<ActorComponent>(user, out var actor))
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("cmu-cia-label"),
                Act = () => _dialog.OpenDialog(actor.PlayerSession, Loc.GetString("cmu-cia-label"),
                    Loc.GetString("cmu-cia-label-prompt"), (string text) =>
                    {
                        if (TerminatingOrDeleted(ent.Owner) || TerminatingOrDeleted(user) ||
                            !_hands.IsHolding(user, ent.Owner) || !_access.IsAllowed(user, ent.Owner))
                            return;
                        var label = new StringBuilder();
                        foreach (var ch in text)
                        {
                            if (char.IsLetterOrDigit(ch) || ch is ' ' or '-')
                                label.Append(ch);
                            if (label.Length == 24)
                                break;
                        }
                        ent.Comp.Label = label.ToString().Trim() is { Length: > 0 } value ? value : "CIA";
                    }),
            });
        }
        if (ent.Comp.Disguise == null)
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("cmu-cia-restore"),
            Act = () =>
            {
                ent.Comp.Disguise = null;
                _items.SetSize(ent, "Tiny");
                var proto = MetaData(ent).EntityPrototype!;
                _meta.SetEntityName(ent, proto.Name);
                _meta.SetEntityDescription(ent, proto.Description);
                Dirty(ent);
            },
        });
    }

    private void OnExamine(Entity<CMUCIAClothComponent> ent, ref ExaminedEvent args)
    {
        if (Trained(args.Examiner))
            args.PushMarkup(Loc.GetString("cmu-cia-left", ("count", ent.Comp.Uses)));
    }

    private bool Behind(EntityUid user, EntityUid target)
    {
        if (user == target || !HasComp<HumanoidProfileComponent>(target) || !_mobs.IsAlive(target))
            return false;
        var (pos, angle) = _transform.GetWorldPositionRotation(target);
        var (origin, facing) = _transform.GetWorldPositionRotation(user);
        var delta = pos - origin;
        return delta.LengthSquared() is > 0.01f and <= 2.25f &&
            facing.GetCardinalDir() == angle.GetCardinalDir() && Vector2.Dot(Vector2.Normalize(delta), angle.ToWorldVec()) > 0.7f;
    }

    private void OnCloth(Entity<CMUCIAClothComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !Trained(args.User) || ent.Comp.Uses <= 0 ||
            ent.Comp.Target != null || HasComp<CMUCIARestrainedComponent>(target) || !_hands.IsHolding(args.User, ent.Owner))
            return;
        if (!Behind(args.User, target))
        {
            _popup.PopupEntity(Loc.GetString("cmu-cia-behind"), ent, args.User);
            return;
        }
        args.Handled = Start(ent, args.User, target, 4);
        if (!args.Handled)
            return;
        ent.Comp.Target = target;
        var grip = EnsureComp<CMUCIARestrainedComponent>(target);
        grip.Cloth = ent.Owner;
        grip.User = args.User;
        grip.Expires = _timing.CurTime + TimeSpan.FromSeconds(5);
        _inventory.TryUnequip(target, "mask", silent: true, force: true);
        var cover = SpawnAtPosition("CMMaskSterile", Transform(target).Coordinates);
        if (_inventory.TryEquip(target, cover, "mask", silent: true, force: true))
            grip.Cover = cover;
        else
            QueueDel(cover);
        _popup.PopupEntity(Loc.GetString("cmu-cia-grab", ("user", args.User), ("target", target)), target);
    }

    private void Release(Entity<CMUCIAClothComponent> ent)
    {
        var target = ent.Comp.Target;
        ent.Comp.Target = null;
        if (!TryComp<CMUCIARestrainedComponent>(target, out var grip) || grip.Cloth != ent.Owner)
            return;
        if (grip.Cover is { } cover)
            QueueDel(cover);
        RemCompDeferred<CMUCIARestrainedComponent>(target.Value);
    }

    public override void Update(float frameTime)
    {
        // A deleted operator cannot receive a do-after cancellation.
        var query = EntityQueryEnumerator<CMUCIARestrainedComponent>();
        while (query.MoveNext(out var uid, out var grip))
        {
            if (!TerminatingOrDeleted(grip.User) && _timing.CurTime < grip.Expires)
                continue;
            if (TryComp<CMUCIAClothComponent>(grip.Cloth, out var cloth))
                Release((grip.Cloth, cloth));
            else
                RemCompDeferred<CMUCIARestrainedComponent>(uid);
        }
    }

    private void OnClothDone(Entity<CMUCIAClothComponent> ent, ref CMUCIAToolDoAfterEvent args)
    {
        if (ent.Comp.Target is not { } target)
            return;
        Release(ent);
        if (args.Handled || args.Cancelled || args.Target != target || ent.Comp.Uses <= 0 ||
            !Trained(args.User) || !_hands.IsHolding(args.User, ent.Owner) || !Behind(args.User, target))
            return;
        args.Handled = true;
        if (_stun.TryParalyze(target, TimeSpan.FromSeconds(25), true))
            ent.Comp.Uses--;
    }

    private bool Start(EntityUid item, EntityUid user, EntityUid target, int seconds)
    {
        return _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(seconds),
            new CMUCIAToolDoAfterEvent(), item, target: target, used: item)
        { NeedHand = true, BreakOnMove = true, BreakOnDamage = true });
    }

    private bool CanTune(EntityUid door) => HasComp<AirlockComponent>(door) &&
        TryComp<DoorComponent>(door, out var state) && state.State == DoorState.Closed && !_acid.CMUIsAcidProof(door);

    private void OnTune(Entity<CMUCIATunerComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !Trained(args.User))
            return;
        if (TryComp<RMCApcComponent>(target, out var apc))
            _power.CMUUnlockPanel((target, apc));
        else if (TryComp<RMCDoorButtonComponent>(target, out var button))
            _buttons.CMUActivateDoorButton((target, button), new ActivateInWorldEvent(args.User, target, true), true);
        else if (!CanTune(target) || !Start(ent, args.User, target, 1))
            return;
        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("cmu-cia-tuning", ("user", args.User), ("target", target)), target);
    }

    private void OnTuneDone(Entity<CMUCIATunerComponent> ent, ref CMUCIAToolDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } door || !CanTune(door) ||
            !Trained(args.User) || !_hands.IsHolding(args.User, ent.Owner) || !_interaction.InRangeUnobstructed(args.User, door))
            return;
        args.Handled = true;
        if (TryComp<DoorBoltComponent>(door, out var bolts))
            _doors.SetBoltsDown((door, bolts), false);
        _doors.TryOpen(door);
    }
}
