using Content.Shared._RMC14.BlurredVision;
using Content.Shared._RMC14.Body;
using Content.Shared._RMC14.Xenonids.Alchemist;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.StatusEffect;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Xenomorphs.Alchemist;

public sealed partial class CMUAlchemistEffectsSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedRMCBloodstreamSystem _blood = default!;
    [Dependency] private MobStateSystem _mob = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private StatusEffectQuerySystem _status = default!;

    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUHumanMedicalComponent, CMUAlchemistInjectedEvent>(OnInjected);
    }

    private void OnInjected(Entity<CMUHumanMedicalComponent> patient, ref CMUAlchemistInjectedEvent args)
    {
        if (_mob.IsDead(patient))
            return;

        if (args.Mixture == AlchemistMixture.Vapinine)
        {
            _status.TryAddStatusEffect<RMCBlindedComponent>(patient, "Blinded",
                TimeSpan.FromSeconds(1 + 3 * args.Strength), true);
            _popup.PopupEntity(Loc.GetString("cmu-alchemist-blur"), patient, patient);
            return;
        }

        var effects = EnsureComp<CMUAlchemistEffectsComponent>(patient);
        var now = _timing.CurTime;
        var until = now + TimeSpan.FromSeconds(4 + 10 * args.Strength);
        string? message = null;
        switch (args.Mixture)
        {
            case AlchemistMixture.Sagunine:
                Extend(ref effects.SagunineUntil, until);
                message = "cmu-alchemist-tremor";
                break;
            case AlchemistMixture.Cholinine:
                Extend(ref effects.CholinineUntil, until);
                message = "cmu-alchemist-trigger";
                break;
            case AlchemistMixture.Pyrinine:
                Extend(ref effects.PyrinineUntil, until);
                message = "cmu-alchemist-recoil";
                break;
            case AlchemistMixture.Crynine:
                Extend(ref effects.CrynineUntil, until);
                message = "cmu-alchemist-numb";
                break;
            // Repeated injections must neither restart the delay nor shorten an existing exposure.
            case AlchemistMixture.Noctine:
                if (effects.NoctineUntil <= now)
                    effects.NoctineOnset = now + TimeSpan.FromSeconds(4);
                Extend(ref effects.NoctineUntil, until + TimeSpan.FromSeconds(4));
                break;
            case AlchemistMixture.Xenosterine:
                if (effects.XenosterineUntil <= now)
                    effects.XenosterineOnset = now + TimeSpan.FromSeconds(3);
                Extend(ref effects.XenosterineUntil, until + TimeSpan.FromSeconds(3));
                break;
        }

        Dirty(patient.Owner, effects);
        if (message != null)
            _popup.PopupEntity(Loc.GetString(message), patient, patient);
    }

    private static void Extend(ref TimeSpan expiry, TimeSpan until)
    {
        if (until > expiry)
            expiry = until;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;

        _nextCheck = now + TimeSpan.FromSeconds(0.25);
        var query = EntityQueryEnumerator<CMUAlchemistEffectsComponent>();
        while (query.MoveNext(out var uid, out var effects))
        {
            if (_mob.IsDead(uid) || !_blood.TryGetBloodSolution(uid, out var blood))
            {
                RemCompDeferred<CMUAlchemistEffectsComponent>(uid);
                continue;
            }

            var changed = false;
            var active = false;
            void Check(AlchemistMixture mixture, ref TimeSpan expiry)
            {
                if (expiry == TimeSpan.Zero)
                    return;

                if (now < expiry && blood.ContainsPrototype(XenoAlchemistSystem.GetReagent(mixture)))
                {
                    active = true;
                    return;
                }

                expiry = TimeSpan.Zero;
                changed = true;
            }

            Check(AlchemistMixture.Sagunine, ref effects.SagunineUntil);
            Check(AlchemistMixture.Cholinine, ref effects.CholinineUntil);
            Check(AlchemistMixture.Pyrinine, ref effects.PyrinineUntil);
            Check(AlchemistMixture.Crynine, ref effects.CrynineUntil);
            Check(AlchemistMixture.Noctine, ref effects.NoctineUntil);
            Check(AlchemistMixture.Xenosterine, ref effects.XenosterineUntil);
            if (!active)
                RemCompDeferred<CMUAlchemistEffectsComponent>(uid);
            else if (changed)
                Dirty(uid, effects);
        }
    }
}
