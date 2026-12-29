using System;

namespace Galaxy.Api;

public enum ListenerType
{
    LISTENER_TYPE_BEGIN = 0,
    LOBBY_LIST = 1,
    LOBBY_CREATED = 2,
    LOBBY_ENTERED = 3,
    LOBBY_LEFT = 4,
    LOBBY_DATA = 5,
    LOBBY_MEMBER_STATE = 6,
    LOBBY_OWNER_CHANGE = 7,
    AUTH = 8,
    LOBBY_MESSAGE = 9,
    NETWORKING = 10,
    SERVER_NETWORKING = 11,
    USER_DATA = 12,
    USER_STATS_AND_ACHIEVEMENTS_RETRIEVE = 13,
    STATS_AND_ACHIEVEMENTS_STORE = 14,
    ACHIEVEMENT_CHANGE = 15,
    LEADERBOARDS_RETRIEVE = 16,
    LEADERBOARD_ENTRIES_RETRIEVE = 17,
    LEADERBOARD_SCORE_UPDATE_LISTENER = 18,
    PERSONA_DATA_CHANGED = 19,
    RICH_PRESENCE_CHANGE_LISTENER = 20,
    GAME_JOIN_REQUESTED_LISTENER = 21,
    OPERATIONAL_STATE_CHANGE = 22,
    FRIEND_LIST_RETRIEVE = 23,
    ENCRYPTED_APP_TICKET_RETRIEVE = 24,
    ACCESS_TOKEN_CHANGE = 25,
    LEADERBOARD_RETRIEVE = 26,
    SPECIFIC_USER_DATA = 27,
    INVITATION_SEND = 28,
    RICH_PRESENCE_LISTENER = 29,
    GAME_INVITATION_RECEIVED_LISTENER = 30,
    NOTIFICATION_LISTENER = 31,
    LOBBY_DATA_RETRIEVE = 32,
}

public enum LobbyType
{
    LOBBY_TYPE_PRIVATE = 0,
    LOBBY_TYPE_FRIENDS_ONLY = 1,
    LOBBY_TYPE_PUBLIC = 2,
    LOBBY_TYPE_INVISIBLE = 3,
}

public enum LobbyTopologyType
{
    DEPRECATED_LOBBY_TOPOLOGY_TYPE_FCM_HOST_MIGRATION = 0,
    LOBBY_TOPOLOGY_TYPE_FCM = 1,
    LOBBY_TOPOLOGY_TYPE_STAR = 2,
    LOBBY_TOPOLOGY_TYPE_CONNECTIONLESS = 3,
    LOBBY_TOPOLOGY_TYPE_FCM_OWNERSHIP_TRANSITION = 4,
}

public enum LobbyCreateResult
{
    LOBBY_CREATE_RESULT_SUCCESS = 0,
    LOBBY_CREATE_RESULT_ERROR = 1,
    LOBBY_CREATE_RESULT_CONNECTION_FAILURE = 2,
}

public enum LobbyEnterResult
{
    LOBBY_ENTER_RESULT_SUCCESS = 0,
    LOBBY_ENTER_RESULT_LOBBY_DOES_NOT_EXIST = 1,
    LOBBY_ENTER_RESULT_LOBBY_IS_FULL = 2,
    LOBBY_ENTER_RESULT_ERROR = 3,
    LOBBY_ENTER_RESULT_CONNECTION_FAILURE = 4,
}

public enum LobbyMemberStateChange
{
    LOBBY_MEMBER_STATE_CHANGED_ENTERED = 1,
    LOBBY_MEMBER_STATE_CHANGED_LEFT = 2,
    LOBBY_MEMBER_STATE_CHANGED_DISCONNECTED = 4,
    LOBBY_MEMBER_STATE_CHANGED_KICKED = 8,
    LOBBY_MEMBER_STATE_CHANGED_BANNED = 16,
}

public enum P2PSendType
{
    P2P_SEND_UNRELIABLE = 0,
    P2P_SEND_RELIABLE = 1,
    P2P_SEND_UNRELIABLE_IMMEDIATE = 2,
    P2P_SEND_RELIABLE_IMMEDIATE = 3,
}

public class GalaxyID : IEquatable<GalaxyID>
{
    public enum IDType
    {
        ID_TYPE_UNASSIGNED = 0,
        ID_TYPE_LOBBY = 1,
        ID_TYPE_USER = 2,
    }

    private readonly ulong _value;
    public GalaxyID() => _value = 0;
    public GalaxyID(ulong value) => _value = value;
    public bool IsValid() => _value != 0;
    public ulong ToUint64() => _value;
    public ulong GetRealID() => _value & 0x00FFFFFFFFFFFFFFul;
    public static GalaxyID FromRealID(IDType type, ulong value) => new(((ulong)type << 56) | (value & 0x00FFFFFFFFFFFFFFul));
    public bool Equals(GalaxyID other) => other is not null && _value == other._value;
    public override bool Equals(object obj) => obj is GalaxyID g && Equals(g);
    public override int GetHashCode() => _value.GetHashCode();
    public static bool operator ==(GalaxyID a, GalaxyID b) => ReferenceEquals(a, b) || (a is not null && a.Equals(b));
    public static bool operator !=(GalaxyID a, GalaxyID b) => !(a == b);
}

public class InitParams : IDisposable
{
    public InitParams(string clientID, string clientSecret) { }
    public InitParams(string clientID, string clientSecret, string configFilePath) { }
    public virtual void Dispose() { }
}

public class IGalaxyListener : IDisposable
{
    public virtual void Dispose() { }
}

public abstract class GalaxyTypeAwareListenerAuth : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.AUTH;
}

public abstract class IAuthListener : GalaxyTypeAwareListenerAuth
{
    public enum FailureReason
    {
        FAILURE_REASON_UNDEFINED = 0,
        FAILURE_REASON_GALAXY_SERVICE_NOT_AVAILABLE = 1,
        FAILURE_REASON_GALAXY_SERVICE_NOT_SIGNED_IN = 2,
        FAILURE_REASON_CONNECTION_FAILURE = 3,
        FAILURE_REASON_NO_LICENSE = 4,
        FAILURE_REASON_INVALID_CREDENTIALS = 5,
        FAILURE_REASON_GALAXY_NOT_INITIALIZED = 6,
        FAILURE_REASON_EXTERNAL_SERVICE_FAILURE = 7,
    }

    public abstract void OnAuthSuccess();
    public abstract void OnAuthFailure(FailureReason reason);
    public abstract void OnAuthLost();
}

public abstract class GalaxyTypeAwareListenerGameJoinRequested : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.GAME_JOIN_REQUESTED_LISTENER;
}

public abstract class IGameJoinRequestedListener : GalaxyTypeAwareListenerGameJoinRequested
{
    public abstract void OnGameJoinRequested(GalaxyID userID, string connectionString);
}

public abstract class GalaxyTypeAwareListenerLobbyCreated : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.LOBBY_CREATED;
}

public abstract class ILobbyCreatedListener : GalaxyTypeAwareListenerLobbyCreated
{
    public abstract void OnLobbyCreated(GalaxyID lobbyID, LobbyCreateResult result);
}

public abstract class GalaxyTypeAwareListenerLobbyData : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.LOBBY_DATA;
}

public abstract class ILobbyDataListener : GalaxyTypeAwareListenerLobbyData
{
    public abstract void OnLobbyDataUpdated(GalaxyID lobbyID, GalaxyID memberID);
}

public abstract class GalaxyTypeAwareListenerLobbyDataRetrieve : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.LOBBY_DATA_RETRIEVE;
}

public abstract class ILobbyDataRetrieveListener : GalaxyTypeAwareListenerLobbyDataRetrieve
{
    public enum FailureReason
    {
        FAILURE_REASON_UNDEFINED = 0,
        FAILURE_REASON_LOBBY_DOES_NOT_EXIST = 1,
        FAILURE_REASON_CONNECTION_FAILURE = 2,
    }

    public abstract void OnLobbyDataRetrieveSuccess(GalaxyID lobbyID);
    public abstract void OnLobbyDataRetrieveFailure(GalaxyID lobbyID, FailureReason failureReason);
}

public abstract class GalaxyTypeAwareListenerLobbyEntered : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.LOBBY_ENTERED;
}

public abstract class ILobbyEnteredListener : GalaxyTypeAwareListenerLobbyEntered
{
    public abstract void OnLobbyEntered(GalaxyID lobbyID, LobbyEnterResult result);
}

public abstract class GalaxyTypeAwareListenerLobbyLeft : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.LOBBY_LEFT;
}

public abstract class ILobbyLeftListener : GalaxyTypeAwareListenerLobbyLeft
{
    public enum LobbyLeaveReason
    {
        LOBBY_LEAVE_REASON_UNDEFINED = 0,
        LOBBY_LEAVE_REASON_USER_LEFT = 1,
        LOBBY_LEAVE_REASON_LOBBY_CLOSED = 2,
        LOBBY_LEAVE_REASON_CONNECTION_LOST = 3,
    }

    public abstract void OnLobbyLeft(GalaxyID lobbyID, LobbyLeaveReason leaveReason);
}

public abstract class GalaxyTypeAwareListenerLobbyMemberState : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.LOBBY_MEMBER_STATE;
}

public abstract class ILobbyMemberStateListener : GalaxyTypeAwareListenerLobbyMemberState
{
    public abstract void OnLobbyMemberStateChanged(GalaxyID lobbyID, GalaxyID memberID, LobbyMemberStateChange memberStateChange);
}

public abstract class GalaxyTypeAwareListenerOperationalStateChange : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.OPERATIONAL_STATE_CHANGE;
}

public abstract class IOperationalStateChangeListener : GalaxyTypeAwareListenerOperationalStateChange
{
    public abstract void OnOperationalStateChanged(uint operationalState);
}

public abstract class GalaxyTypeAwareListenerRichPresence : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.RICH_PRESENCE_LISTENER;
}

public abstract class IRichPresenceListener : GalaxyTypeAwareListenerRichPresence
{
    public abstract void OnRichPresenceUpdated(GalaxyID userID);
}

public abstract class GalaxyTypeAwareListenerSpecificUserData : IGalaxyListener
{
    public static ListenerType GetListenerType() => ListenerType.SPECIFIC_USER_DATA;
}

public abstract class ISpecificUserDataListener : GalaxyTypeAwareListenerSpecificUserData
{
    public abstract void OnSpecificUserDataUpdated(GalaxyID userID);
}

public class IListenerRegistrar
{
    public virtual void Register(ListenerType listenerType, IGalaxyListener listener) { }
    public virtual void Unregister(ListenerType listenerType, IGalaxyListener listener) { }
}

public class IUser
{
    public virtual GalaxyID GetGalaxyID() => new();
    public virtual void SetUserData(string key, string value) { }
    public virtual string GetUserData(string key, GalaxyID userID = null) => string.Empty;
    public virtual bool IsUserDataAvailable(GalaxyID userID = null) => false;
    public virtual void RequestUserData(GalaxyID userID = null) { }
    public virtual void SignInSteam(byte[] steamAppTicket, uint steamAppTicketSize, string personaName) { }
    public virtual void SignInGalaxy(bool requireOnline = false) { }
}

public class IFriends
{
    public virtual uint GetFriendCount() => 0;
    public virtual GalaxyID GetFriendByIndex(uint index) => new();
    public virtual string GetFriendPersonaName(GalaxyID userID) => string.Empty;
    public virtual void RequestRichPresence(GalaxyID userID = null) { }
    public virtual string GetRichPresence(string key, GalaxyID userID = null) => string.Empty;
    public virtual void ShowOverlayInviteDialog(string connectionString) { }
}

public class IMatchmaking
{
    public virtual void CreateLobby(LobbyType lobbyType, uint maxMembers, bool joinable, LobbyTopologyType lobbyTopologyType) { }
    public virtual void JoinLobby(GalaxyID lobbyID) { }
    public virtual void LeaveLobby(GalaxyID lobbyID) { }
    public virtual void RequestLobbyData(GalaxyID lobbyID) { }
    public virtual void RequestLobbyData(GalaxyID lobbyID, ILobbyDataRetrieveListener listener) { }
    public virtual string GetLobbyData(GalaxyID lobbyID, string key) => string.Empty;
    public virtual void SetLobbyData(GalaxyID lobbyID, string key, string value) { }
    public virtual void SetLobbyType(GalaxyID lobbyID, LobbyType lobbyType) { }
    public virtual GalaxyID GetLobbyOwner(GalaxyID lobbyID) => new();
    public virtual uint GetNumLobbyMembers(GalaxyID lobbyID) => 0;
    public virtual GalaxyID GetLobbyMemberByIndex(GalaxyID lobbyID, uint index) => new();
}

public class INetworking
{
    public virtual int GetPingWith(GalaxyID galaxyID) => 0;
    public virtual bool SendP2PPacket(GalaxyID galaxyID, byte[] data, uint dataSize, P2PSendType sendType) => false;
    public virtual bool ReadP2PPacket(byte[] dest, uint destSize, ref uint outMsgSize, ref GalaxyID outGalaxyID) { outMsgSize = 0; outGalaxyID = new(); return false; }
}

public class IStats
{
    public virtual void ResetStatsAndAchievements() { }
}

public static class GalaxyInstance
{
    private static readonly IUser _user = new();
    private static readonly IFriends _friends = new();
    private static readonly IMatchmaking _matchmaking = new();
    private static readonly INetworking _networking = new();
    private static readonly IStats _stats = new();
    private static readonly IListenerRegistrar _registrar = new();

    public static void Init(InitParams initParams) { }
    public static void ProcessData() { }
    public static void Shutdown(bool unloadModule = true) { }
    public static IUser User() => _user;
    public static IFriends Friends() => _friends;
    public static IMatchmaking Matchmaking() => _matchmaking;
    public static INetworking Networking() => _networking;
    public static IStats Stats() => _stats;
    public static IListenerRegistrar ListenerRegistrar() => _registrar;
}
