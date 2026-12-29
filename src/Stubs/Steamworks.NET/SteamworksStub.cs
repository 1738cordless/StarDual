using System;
using System.Runtime.InteropServices;

namespace Steamworks;

public enum EResult
{
    k_EResultNone = 0,
    k_EResultOK = 1,
    k_EResultFail = 2,
    k_EResultNoConnection = 3,
}

public enum EFriendFlags
{
    k_EFriendFlagNone = 0x00,
    k_EFriendFlagImmediate = 0x04,
    k_EFriendFlagAll = 0xFFFF,
}

public enum ELobbyType
{
    k_ELobbyTypePrivate = 0,
    k_ELobbyTypeFriendsOnly = 1,
    k_ELobbyTypePublic = 2,
    k_ELobbyTypeInvisible = 3,
}

public enum EChatRoomEnterResponse : uint
{
    k_EChatRoomEnterResponseSuccess = 1,
    k_EChatRoomEnterResponseDoesntExist = 2,
    k_EChatRoomEnterResponseNotAllowed = 3,
    k_EChatRoomEnterResponseFull = 4,
    k_EChatRoomEnterResponseError = 5,
}

public enum EGamepadTextInputMode
{
    k_EGamepadTextInputModeNormal = 0,
    k_EGamepadTextInputModePassword = 1,
}

public enum EGamepadTextInputLineMode
{
    k_EGamepadTextInputLineModeSingleLine = 0,
    k_EGamepadTextInputLineModeMultipleLines = 1,
}

public enum ESteamNetworkingConnectionState
{
    k_ESteamNetworkingConnectionState_None = 0,
    k_ESteamNetworkingConnectionState_Connecting = 1,
    k_ESteamNetworkingConnectionState_FindingRoute = 2,
    k_ESteamNetworkingConnectionState_Connected = 3,
    k_ESteamNetworkingConnectionState_ClosedByPeer = 4,
    k_ESteamNetworkingConnectionState_ProblemDetectedLocally = 5,
}

public enum ESteamNetworkingConfigValue
{
    k_ESteamNetworkingConfig_Invalid = 0,
    k_ESteamNetworkingConfig_TimeoutInitial = 24,
    k_ESteamNetworkingConfig_TimeoutConnected = 25,
    k_ESteamNetworkingConfig_SendBufferSize = 9,
}

public enum ESteamNetworkingConfigDataType
{
    k_ESteamNetworkingConfig_Int32 = 1,
    k_ESteamNetworkingConfig_Int64 = 2,
    k_ESteamNetworkingConfig_Float = 3,
    k_ESteamNetworkingConfig_String = 4,
    k_ESteamNetworkingConfig_Ptr = 5,
}

public struct AppId_t : IEquatable<AppId_t>
{
    public static readonly AppId_t Invalid = new(0);
    public uint m_AppId;
    public AppId_t(uint value) => m_AppId = value;
    public bool Equals(AppId_t other) => m_AppId == other.m_AppId;
    public override bool Equals(object obj) => obj is AppId_t o && Equals(o);
    public override int GetHashCode() => m_AppId.GetHashCode();
    public static bool operator ==(AppId_t a, AppId_t b) => a.m_AppId == b.m_AppId;
    public static bool operator !=(AppId_t a, AppId_t b) => a.m_AppId != b.m_AppId;
}

public struct CGameID
{
    public ulong m_GameID;
    public CGameID(ulong id) => m_GameID = id;
    public AppId_t AppID() => new((uint)(m_GameID & 0xFFFFFFul));
}

public struct CSteamID : IEquatable<CSteamID>
{
    public static readonly CSteamID Nil = new(0);
    public ulong m_SteamID;
    public CSteamID(ulong ulSteamID) => m_SteamID = ulSteamID;
    public void Clear() => m_SteamID = 0;
    public bool IsValid() => m_SteamID != 0;
    public bool IsLobby() => false;
    public bool Equals(CSteamID other) => m_SteamID == other.m_SteamID;
    public override bool Equals(object obj) => obj is CSteamID o && Equals(o);
    public override int GetHashCode() => m_SteamID.GetHashCode();
    public static bool operator ==(CSteamID a, CSteamID b) => a.m_SteamID == b.m_SteamID;
    public static bool operator !=(CSteamID a, CSteamID b) => a.m_SteamID != b.m_SteamID;
}

public struct SteamAPICall_t
{
    public static readonly SteamAPICall_t Invalid = new(0);
    public ulong m_SteamAPICall;
    public SteamAPICall_t(ulong value) => m_SteamAPICall = value;
}

public struct HSteamNetConnection : IEquatable<HSteamNetConnection>
{
    public static readonly HSteamNetConnection Invalid = new(0);
    public uint m_HSteamNetConnection;
    public HSteamNetConnection(uint value) => m_HSteamNetConnection = value;
    public bool Equals(HSteamNetConnection other) => m_HSteamNetConnection == other.m_HSteamNetConnection;
    public override bool Equals(object obj) => obj is HSteamNetConnection o && Equals(o);
    public override int GetHashCode() => m_HSteamNetConnection.GetHashCode();
    public static bool operator ==(HSteamNetConnection a, HSteamNetConnection b) => a.m_HSteamNetConnection == b.m_HSteamNetConnection;
    public static bool operator !=(HSteamNetConnection a, HSteamNetConnection b) => a.m_HSteamNetConnection != b.m_HSteamNetConnection;
}

public struct HSteamListenSocket : IEquatable<HSteamListenSocket>
{
    public static readonly HSteamListenSocket Invalid = new(0);
    public uint m_HSteamListenSocket;
    public HSteamListenSocket(uint value) => m_HSteamListenSocket = value;
    public bool Equals(HSteamListenSocket other) => m_HSteamListenSocket == other.m_HSteamListenSocket;
    public override bool Equals(object obj) => obj is HSteamListenSocket o && Equals(o);
    public override int GetHashCode() => m_HSteamListenSocket.GetHashCode();
    public static bool operator ==(HSteamListenSocket a, HSteamListenSocket b) => a.m_HSteamListenSocket == b.m_HSteamListenSocket;
    public static bool operator !=(HSteamListenSocket a, HSteamListenSocket b) => a.m_HSteamListenSocket != b.m_HSteamListenSocket;
}

public struct HSteamNetPollGroup : IEquatable<HSteamNetPollGroup>
{
    public static readonly HSteamNetPollGroup Invalid = new(0);
    public uint m_HSteamNetPollGroup;
    public HSteamNetPollGroup(uint value) => m_HSteamNetPollGroup = value;
    public bool Equals(HSteamNetPollGroup other) => m_HSteamNetPollGroup == other.m_HSteamNetPollGroup;
    public override bool Equals(object obj) => obj is HSteamNetPollGroup o && Equals(o);
    public override int GetHashCode() => m_HSteamNetPollGroup.GetHashCode();
    public static bool operator ==(HSteamNetPollGroup a, HSteamNetPollGroup b) => a.m_HSteamNetPollGroup == b.m_HSteamNetPollGroup;
    public static bool operator !=(HSteamNetPollGroup a, HSteamNetPollGroup b) => a.m_HSteamNetPollGroup != b.m_HSteamNetPollGroup;
}

public struct SteamNetworkingIdentity
{
    private CSteamID _id;
    public void SetSteamID(CSteamID id) => _id = id;
    public CSteamID GetSteamID() => _id;
}

public struct SteamNetworkingConfigValue_t
{
    [StructLayout(LayoutKind.Explicit)]
    public struct OptionValue
    {
        [FieldOffset(0)] public int m_int32;
        [FieldOffset(0)] public long m_int64;
        [FieldOffset(0)] public float m_float;
        [FieldOffset(0)] public IntPtr m_ptr;
    }

    public ESteamNetworkingConfigValue m_eValue;
    public ESteamNetworkingConfigDataType m_eDataType;
    public OptionValue m_val;
}

public struct SteamNetConnectionInfo_t
{
    public SteamNetworkingIdentity m_identityRemote;
    public ESteamNetworkingConnectionState m_eState;
}

public struct SteamNetworkingQuickConnectionStatus
{
    public ESteamNetworkingConnectionState m_eState;
    public int m_nPing;
}

public struct SteamNetworkingMessage_t
{
    public IntPtr m_pData;
    public int m_cbSize;
    public HSteamNetConnection m_conn;
    public static void Release(IntPtr pointer) { }
}

public struct GameOverlayActivated_t { public byte m_bActive; }
public struct EncryptedAppTicketResponse_t { public EResult m_eResult; }
public struct GamepadTextInputDismissed_t { public bool m_bSubmitted; public uint m_unSubmittedText; }
public struct LobbyEnter_t { public ulong m_ulSteamIDLobby; public uint m_EChatRoomEnterResponse; }
public struct LobbyCreated_t { public EResult m_eResult; public ulong m_ulSteamIDLobby; }
public struct LobbyDataUpdate_t { public ulong m_ulSteamIDLobby; public ulong m_ulSteamIDMember; public byte m_bSuccess; }
public struct LobbyChatUpdate_t { public ulong m_ulSteamIDLobby; public ulong m_ulSteamIDUserChanged; public ulong m_ulSteamIDMakingChange; public uint m_rgfChatMemberStateChange; }
public struct GameLobbyJoinRequested_t { public CSteamID m_steamIDLobby; public CSteamID m_steamIDFriend; }
public struct FriendGameInfo_t { public CGameID m_gameID; public CSteamID m_steamIDLobby; }
public struct SteamNetConnectionStatusChangedCallback_t
{
    public HSteamNetConnection m_hConn;
    public SteamNetConnectionInfo_t m_info;
    public ESteamNetworkingConnectionState m_eOldState;
}

public sealed class Callback<T> : IDisposable
{
    public delegate void DispatchDelegate(T param);
    public static Callback<T> Create(DispatchDelegate func) => new();
    public void Unregister() { }
    public void Dispose() { }
}

public sealed class CallResult<T> : IDisposable
{
    public delegate void APIDispatchDelegate(T param, bool bIOFailure);
    public static CallResult<T> Create(APIDispatchDelegate func = null) => new();
    public void Set(SteamAPICall_t hAPICall, APIDispatchDelegate func = null) { }
    public void Dispose() { }
}

public static class SteamAPI
{
    public static bool Init() => false;
    public static bool IsSteamRunning() => false;
    public static void RunCallbacks() { }
    public static void Shutdown() { }
}

public static class SteamUser
{
    public static bool BLoggedOn() => false;
    public static CSteamID GetSteamID() => CSteamID.Nil;
    public static SteamAPICall_t RequestEncryptedAppTicket(byte[] pDataToInclude, int cbDataToInclude) => SteamAPICall_t.Invalid;
    public static bool GetEncryptedAppTicket(byte[] pTicket, int cbMaxTicket, out uint pcbTicket) { pcbTicket = 0; return false; }
}

public static class SteamUtils
{
    public static AppId_t GetAppID() => new(413150);
    public static bool IsSteamRunningOnSteamDeck() => false;
    public static bool ShowGamepadTextInput(EGamepadTextInputMode eInputMode, EGamepadTextInputLineMode eLineInputMode, string pchDescription, uint unCharMax, string pchExistingText) => false;
    public static uint GetEnteredGamepadTextLength() => 0;
    public static bool GetEnteredGamepadTextInput(out string pchText, uint cchText) { pchText = string.Empty; return false; }
}

public static class SteamFriends
{
    public static string GetPersonaName() => "Farmer";
    public static int GetFriendCount(EFriendFlags iFriendFlags) => 0;
    public static CSteamID GetFriendByIndex(int iFriend, EFriendFlags iFriendFlags) => CSteamID.Nil;
    public static bool GetFriendGamePlayed(CSteamID steamIDFriend, out FriendGameInfo_t pFriendGameInfo) { pFriendGameInfo = default; return false; }
    public static bool RequestUserInformation(CSteamID steamIDUser, bool bRequireNameOnly) => false;
    public static string GetFriendPersonaName(CSteamID steamIDFriend) => string.Empty;
    public static void ActivateGameOverlayInviteDialog(CSteamID steamIDLobby) { }
}

public static class SteamUserStats
{
    public static bool ResetAllStats(bool bAchievementsToo) => false;
    public static bool SetAchievement(string pchName) => false;
    public static bool StoreStats() => false;
}

public static class SteamMatchmaking
{
    public static SteamAPICall_t CreateLobby(ELobbyType eLobbyType, int cMaxMembers) => SteamAPICall_t.Invalid;
    public static SteamAPICall_t JoinLobby(CSteamID steamIDLobby) => SteamAPICall_t.Invalid;
    public static void LeaveLobby(CSteamID steamIDLobby) { }
    public static bool RequestLobbyData(CSteamID steamIDLobby) => false;
    public static string GetLobbyData(CSteamID steamIDLobby, string pchKey) => string.Empty;
    public static bool SetLobbyData(CSteamID steamIDLobby, string pchKey, string pchValue) => false;
    public static bool SetLobbyJoinable(CSteamID steamIDLobby, bool bLobbyJoinable) => false;
    public static bool SetLobbyType(CSteamID steamIDLobby, ELobbyType eLobbyType) => false;
    public static CSteamID GetLobbyOwner(CSteamID steamIDLobby) => CSteamID.Nil;
    public static bool GetLobbyGameServer(CSteamID steamIDLobby, out uint punGameServerIP, out ushort punGameServerPort, out CSteamID psteamIDGameServer)
    {
        punGameServerIP = 0; punGameServerPort = 0; psteamIDGameServer = CSteamID.Nil;
        return false;
    }
    public static void SetLobbyGameServer(CSteamID steamIDLobby, uint unGameServerIP, ushort unGameServerPort, CSteamID steamIDGameServer) { }
}

public static class SteamNetworkingUtils
{
    public static void InitRelayNetworkAccess() { }
}

public static class SteamNetworkingSockets
{
    public static HSteamListenSocket CreateListenSocketP2P(int nLocalVirtualPort, int nOptions, SteamNetworkingConfigValue_t[] pOptions) => HSteamListenSocket.Invalid;
    public static HSteamNetConnection ConnectP2P(ref SteamNetworkingIdentity identityRemote, int nRemoteVirtualPort, int nOptions, SteamNetworkingConfigValue_t[] pOptions) => HSteamNetConnection.Invalid;
    public static EResult AcceptConnection(HSteamNetConnection hConn) => EResult.k_EResultFail;
    public static bool CloseConnection(HSteamNetConnection hPeer, int nReason, string pszDebug, bool bEnableLinger) => false;
    public static bool CloseListenSocket(HSteamListenSocket hSocket) => false;
    public static HSteamNetPollGroup CreatePollGroup() => HSteamNetPollGroup.Invalid;
    public static bool DestroyPollGroup(HSteamNetPollGroup hPollGroup) => false;
    public static bool SetConnectionPollGroup(HSteamNetConnection hConn, HSteamNetPollGroup hPollGroup) => false;
    public static bool SetConnectionUserData(HSteamNetConnection hPeer, long nUserData) => false;
    public static bool GetConnectionInfo(HSteamNetConnection hConn, out SteamNetConnectionInfo_t pInfo) { pInfo = default; return false; }
    public static bool GetQuickConnectionStatus(HSteamNetConnection hConn, out SteamNetworkingQuickConnectionStatus pStats) { pStats = default; return false; }
    public static EResult SendMessageToConnection(HSteamNetConnection hConn, IntPtr pData, uint cbData, int nSendFlags, out long pOutMessageNumber) { pOutMessageNumber = 0; return EResult.k_EResultFail; }
    public static EResult FlushMessagesOnConnection(HSteamNetConnection hConn) => EResult.k_EResultFail;
    public static int ReceiveMessagesOnConnection(HSteamNetConnection hConn, IntPtr[] ppOutMessages, int nMaxMessages) => 0;
    public static int ReceiveMessagesOnPollGroup(HSteamNetPollGroup hPollGroup, IntPtr[] ppOutMessages, int nMaxMessages) => 0;
}
