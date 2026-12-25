using System.Linq;
using Content.Shared.Administration;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Server.Administration.Managers;

public sealed partial class AdminManager
{
    private const AdminFlags Required = AdminFlags.Admin | AdminFlags.Round | AdminFlags.Spawn;
    private const AdminFlags OperationTools = Required | AdminFlags.Fun | AdminFlags.Mapping |
        AdminFlags.AdminGhost | AdminFlags.GhostSenses | AdminFlags.FreeZoom | AdminFlags.PlayerList;

    // Keep the exact registration, so revocation can never restore stale database permissions after a reload.
    private readonly Dictionary<ICommonSession, (AdminData Temporary, AdminData? Original)> _gameMasters = new();

    public bool IsGameMaster(ICommonSession session) =>
        _gameMasters.TryGetValue(session, out var entry) && GetAdminData(session) == entry.Temporary;

    public bool CanAppoint(ICommonSession session) =>
        GetAdminData(session)?.HasFlag(Required) == true && !IsGameMaster(session);

    public bool SetGameMaster(ICommonSession actor, ICommonSession target, bool appoint)
    {
        if (!CanAppoint(actor) || actor == target || target.Status != SessionStatus.InGame)
            return false;

        if (!appoint)
            return RevokeGameMaster(target);

        var original = GetAdminData(target, includeDeAdmin: true);
        if (IsGameMaster(target) || original is { Active: false } || CMUIsIngameAdmin(target))
            return false;

        var data = new AdminData
        {
            Active = true,
            Title = Loc.GetString("cmu-operation-gm"),
            Flags = (original?.Flags ?? AdminFlags.None) | (GetAdminData(actor)!.Flags & OperationTools),
            Stealth = original?.Stealth ?? false,
        };
        _gameMasters[target] = (data, original);
        if (_admins.TryGetValue(target, out var existing))
            existing.Data = data;
        else
            _admins.Add(target, new AdminReg(target, data));

        SendPermsChangedEvent(target);
        UpdateAdminStatus(target);
        _chat.DispatchServerMessage(target, Loc.GetString("cmu-operation-appointed"));
        return true;
    }

    public void ClearGameMasters()
    {
        foreach (var session in _gameMasters.Keys.ToArray())
            RevokeGameMaster(session);
    }

    private bool RevokeGameMaster(ICommonSession session)
    {
        if (!_gameMasters.Remove(session, out var entry) ||
            !_admins.TryGetValue(session, out var current) || current.Data != entry.Temporary)
            return false;

        if (entry.Original == null)
            _admins.Remove(session);
        else
            current.Data = entry.Original;

        _cmuIngameAdmins.Remove(session.UserId);
        SendPermsChangedEvent(session);
        UpdateAdminStatus(session);
        _chat.DispatchServerMessage(session, Loc.GetString("cmu-operation-revoked"));
        return true;
    }
}
