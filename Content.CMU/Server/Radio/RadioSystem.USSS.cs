using Content.Shared._RMC14.Deafness;
using Content.Shared.CMU14.Hearing;
using Content.Shared.CMU14.Radio;
using Content.Shared.Radio.Components;

namespace Content.Server.Radio.EntitySystems;

public sealed partial class RadioSystem
{
    private void OnUSSSStartup(Entity<CMUUSSSRadioComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<ActiveRadioComponent>(ent.Owner).Channels.Add(CMUUSSSRadioComponent.Channel);
        EnsureComp<IntrinsicRadioReceiverComponent>(ent.Owner);
        if (!TryComp(ent.Owner, out IntrinsicRadioTransmitterComponent? transmitter))
        {
            transmitter = AddComp<IntrinsicRadioTransmitterComponent>(ent.Owner);
            // A new intrinsic transmitter defaults to MarineCommon.
            transmitter.Channels.Clear();
        }

        transmitter.Channels.Add(CMUUSSSRadioComponent.Channel);
        Dirty(ent.Owner, transmitter);
    }

    private void OnUSSSShutdown(Entity<CMUUSSSRadioComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent.Owner))
            return;

        if (TryComp(ent.Owner, out ActiveRadioComponent? active))
            active.Channels.Remove(CMUUSSSRadioComponent.Channel);
        if (TryComp(ent.Owner, out IntrinsicRadioTransmitterComponent? transmitter))
        {
            transmitter.Channels.Remove(CMUUSSSRadioComponent.Channel);
            Dirty(ent.Owner, transmitter);
        }
    }

    private bool CanHearUSSS(EntityUid receiver) =>
        HasComp<CMUUSSSRadioComponent>(receiver) && HasComp<IntrinsicRadioReceiverComponent>(receiver) &&
        !HasComp<DeafComponent>(receiver) && !HasComp<CMUMuffledHearingComponent>(receiver);
}
