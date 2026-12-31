using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Reflection;
using OpenTaan.Protocol;
using OpenTaan.Protocol.Accounts;
using OpenTaan.Protocol.Agents;
using OpenTaan.Protocol.Bingo;
using OpenTaan.Protocol.Channels;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Chat;
using OpenTaan.Protocol.Connection;
using OpenTaan.Protocol.Friends;
using OpenTaan.Protocol.GamePlay;
using OpenTaan.Protocol.Guilds;
using OpenTaan.Protocol.Handshake;
using OpenTaan.Protocol.Items;
using OpenTaan.Protocol.Lobby;
using OpenTaan.Protocol.Mail;
using OpenTaan.Protocol.Matches;
using OpenTaan.Protocol.PlayTime;
using OpenTaan.Protocol.Quests;
using OpenTaan.Protocol.Rankings;
using OpenTaan.Protocol.Results;
using OpenTaan.Protocol.Rooms;
using OpenTaan.Protocol.Shop;
using OpenTaan.Protocol.SoulMates;
using OpenTaan.Transport;

namespace OpenTaan.Tests.Conformance;

/// <summary>
/// Every recorded body of a packet this server implements, read by its codec and
/// written back, in both directions.
/// </summary>
/// <remarks>
/// A round trip alone cannot catch a codec that reads and writes the same field in
/// the same wrong place, so two checks here do not go through the codecs at all: the
/// registry ids are compared with the contract's table, and where the contract
/// declares a layout, the recorded bytes are read field by field from that
/// declaration and compared with what the codec made of them.
/// </remarks>
public sealed class ProtocolReplayTests
{
    // Every codec, by the id that leads its body. A codec missing from here would
    // never be replayed, so a test below fails when one is.
    private static readonly Dictionary<uint, Func<byte[], Replay>> Codecs = new()
    {
        [PcFirstAccept.RegistryId] = body => Replay.Of(PcFirstAccept.TryRead(body), packet => packet.Write),
        [PqCheckAccount.RegistryId] = body => Replay.Of(PqCheckAccount.TryRead(body), packet => packet.Write),
        [PrCheckAccount.RegistryId] = body => Replay.Of(PrCheckAccount.TryRead(body), packet => packet.Write),
        [PqCreateAccount.RegistryId] = body => Replay.Of(PqCreateAccount.TryRead(body), packet => packet.Write),
        [PrCreateAccount.RegistryId] = body => Replay.Of(PrCreateAccount.TryRead(body), packet => packet.Write),
        [PqUserLogin.RegistryId] = body => Replay.Of(PqUserLogin.TryRead(body), packet => packet.Write),
        [PrUserLogin.RegistryId] = body => Replay.Of(PrUserLogin.TryRead(body), packet => packet.Write),
        [PqExistCharacter.RegistryId] = body => Replay.Of(PqExistCharacter.TryRead(body), packet => packet.Write),
        [PrExistCharacter.RegistryId] = body => Replay.Of(PrExistCharacter.TryRead(body), packet => packet.Write),
        [PrFirstPacket.RegistryId] = body => Replay.Of(PrFirstPacket.TryRead(body), packet => packet.Write),
        [PqNewCharacter.RegistryId] = body => Replay.Of(PqNewCharacter.TryRead(body), packet => packet.Write),
        [PrNewCharacter.RegistryId] = body => Replay.Of(PrNewCharacter.TryRead(body), packet => packet.Write),
        [PqSelectCharacter.RegistryId] = body => Replay.Of(PqSelectCharacter.TryRead(body), packet => packet.Write),
        [PrSelectCharacter.RegistryId] = body => Replay.Of(PrSelectCharacter.TryRead(body), packet => packet.Write),
        [PqConfirmName.RegistryId] = body => Replay.Of(PqConfirmName.TryRead(body), packet => packet.Write),
        [PrConfirmName.RegistryId] = body => Replay.Of(PrConfirmName.TryRead(body), packet => packet.Write),
        [PqDelCharacter.RegistryId] = body => Replay.Of(PqDelCharacter.TryRead(body), packet => packet.Write),
        [PrDelCharacter.RegistryId] = body => Replay.Of(PrDelCharacter.TryRead(body), packet => packet.Write),
        [PcUpdateCash.RegistryId] = body => Replay.Of(PcUpdateCash.TryRead(body), packet => packet.Write),
        [PqSendMail.RegistryId] = body => Replay.Of(PqSendMail.TryRead(body), packet => packet.Write),
        [PrSendMail.RegistryId] = body => Replay.Of(PrSendMail.TryRead(body), packet => packet.Write),
        [PqSetMailState.RegistryId] = body => Replay.Of(PqSetMailState.TryRead(body), packet => packet.Write),
        [PrSetMailState.RegistryId] = body => Replay.Of(PrSetMailState.TryRead(body), packet => packet.Write),
        [PqAcceptMail.RegistryId] = body => Replay.Of(PqAcceptMail.TryRead(body), packet => packet.Write),
        [PrAcceptMail.RegistryId] = body => Replay.Of(PrAcceptMail.TryRead(body), packet => packet.Write),
        [PcUpdateMail.RegistryId] = body => Replay.Of(PcUpdateMail.TryRead(body), packet => packet.Write),
        [PcUpdateInventory.RegistryId] = body => Replay.Of(PcUpdateInventory.TryRead(body), packet => packet.Write),
        [PqUpdateExpiredInventory.RegistryId] = body => Replay.Of(PqUpdateExpiredInventory.TryRead(body), packet => packet.Write),
        [PcExpiredItem.RegistryId] = body => Replay.Of(PcExpiredItem.TryRead(body), packet => packet.Write),
        [PqMoveInventoryItem.RegistryId] = body => Replay.Of(PqMoveInventoryItem.TryRead(body), packet => packet.Write),
        [PrMoveInventoryItem.RegistryId] = body => Replay.Of(PrMoveInventoryItem.TryRead(body), packet => packet.Write),
        [PqDropInventoryItem.RegistryId] = body => Replay.Of(PqDropInventoryItem.TryRead(body), packet => packet.Write),
        [PrDropInventoryItem.RegistryId] = body => Replay.Of(PrDropInventoryItem.TryRead(body), packet => packet.Write),
        [PqUseInventoryItem.RegistryId] = body => Replay.Of(PqUseInventoryItem.TryRead(body), packet => packet.Write),
        [PrUseInventoryItem.RegistryId] = body => Replay.Of(PrUseInventoryItem.TryRead(body), packet => packet.Write),
        [PqShopBuyItem.RegistryId] = body => Replay.Of(PqShopBuyItem.TryRead(body), packet => packet.Write),
        [PrShopBuyItem.RegistryId] = body => Replay.Of(PrShopBuyItem.TryRead(body), packet => packet.Write),
        [PcShopGiftItem.RegistryId] = body => Replay.Of(PcShopGiftItem.TryRead(body), packet => packet.Write),
        [PrShopGiftItem.RegistryId] = body => Replay.Of(PrShopGiftItem.TryRead(body), packet => packet.Write),
        [PcSetBingoCardList.RegistryId] = body => Replay.Of(PcSetBingoCardList.TryRead(body), packet => packet.Write),
        [PcAddBingoCard.RegistryId] = body => Replay.Of(PcAddBingoCard.TryRead(body), packet => packet.Write),
        [PqFillBingoCell.RegistryId] = body => Replay.Of(PqFillBingoCell.TryRead(body), packet => packet.Write),
        [PrFillBingoCell.RegistryId] = body => Replay.Of(PrFillBingoCell.TryRead(body), packet => packet.Write),
        [PqRewardBingoCard.RegistryId] = body => Replay.Of(PqRewardBingoCard.TryRead(body), packet => packet.Write),
        [PrRewardBingoCard.RegistryId] = body => Replay.Of(PrRewardBingoCard.TryRead(body), packet => packet.Write),
        [PqDeleteBingoCard.RegistryId] = body => Replay.Of(PqDeleteBingoCard.TryRead(body), packet => packet.Write),
        [PrDeleteBingoCard.RegistryId] = body => Replay.Of(PrDeleteBingoCard.TryRead(body), packet => packet.Write),
        [PcUpdateQuestList.RegistryId] = body => Replay.Of(PcUpdateQuestList.TryRead(body), packet => packet.Write),
        [QcStart.RegistryId] = body => Replay.Of(QcStart.TryRead(body), packet => packet.Write),
        [QcObjectiveUpdate.RegistryId] = body => Replay.Of(QcObjectiveUpdate.TryRead(body), packet => packet.Write),
        [QcComplete.RegistryId] = body => Replay.Of(QcComplete.TryRead(body), packet => packet.Write),
        [QqReward.RegistryId] = body => Replay.Of(QqReward.TryRead(body), packet => packet.Write),
        [QrReward.RegistryId] = body => Replay.Of(QrReward.TryRead(body), packet => packet.Write),
        [QqAbandon.RegistryId] = body => Replay.Of(QqAbandon.TryRead(body), packet => packet.Write),
        [QrAbandon.RegistryId] = body => Replay.Of(QrAbandon.TryRead(body), packet => packet.Write),
        [PcQuestEmotion.RegistryId] = body => Replay.Of(PcQuestEmotion.TryRead(body), packet => packet.Write),
        [PcQuestFriend.RegistryId] = body => Replay.Of(PcQuestFriend.TryRead(body), packet => packet.Write),
        [PcUpdateExp.RegistryId] = body => Replay.Of(PcUpdateExp.TryRead(body), packet => packet.Write),
        [PcUpdateMoney.RegistryId] = body => Replay.Of(PcUpdateMoney.TryRead(body), packet => packet.Write),
        [PqGetChannelList.RegistryId] = body => Replay.Of(PqGetChannelList.TryRead(body), packet => packet.Write),
        [PrGetChannelList.RegistryId] = body => Replay.Of(PrGetChannelList.TryRead(body), packet => packet.Write),
        [PqChannelMoveTo.RegistryId] = body => Replay.Of(PqChannelMoveTo.TryRead(body), packet => packet.Write),
        [PrChannelMoveTo.RegistryId] = body => Replay.Of(PrChannelMoveTo.TryRead(body), packet => packet.Write),
        [PqLobbyEnter.RegistryId] = body => Replay.Of(PqLobbyEnter.TryRead(body), packet => packet.Write),
        [PrLobbyEnter.RegistryId] = body => Replay.Of(PrLobbyEnter.TryRead(body), packet => packet.Write),
        [PcLobbyInitRoomList.RegistryId] = body => Replay.Of(PcLobbyInitRoomList.TryRead(body), packet => packet.Write),
        [PcLobbyInitUserList.RegistryId] = body => Replay.Of(PcLobbyInitUserList.TryRead(body), packet => packet.Write),
        [PqLobbyLeave.RegistryId] = body => Replay.Of(PqLobbyLeave.TryRead(body), packet => packet.Write),
        [PrLobbyLeave.RegistryId] = body => Replay.Of(PrLobbyLeave.TryRead(body), packet => packet.Write),
        [PcUploadWebImage.RegistryId] = body => Replay.Of(PcUploadWebImage.TryRead(body), packet => packet.Write),
        [PcLobbyUpdateUserList.RegistryId] = body => Replay.Of(PcLobbyUpdateUserList.TryRead(body), packet => packet.Write),
        [PcChatMsg.RegistryId] = body => Replay.Of(PcChatMsg.TryRead(body), packet => packet.Write),
        [PcChatError.RegistryId] = body => Replay.Of(PcChatError.TryRead(body), packet => packet.Write),
        [PcFriendFirst.RegistryId] = body => Replay.Of(PcFriendFirst.TryRead(body), packet => packet.Write),
        [PcFriendList.RegistryId] = body => Replay.Of(PcFriendList.TryRead(body), packet => packet.Write),
        [PcFriendState.RegistryId] = body => Replay.Of(PcFriendState.TryRead(body), packet => packet.Write),
        [PqAddFriend.RegistryId] = body => Replay.Of(PqAddFriend.TryRead(body), packet => packet.Write),
        [PrAddFriend.RegistryId] = body => Replay.Of(PrAddFriend.TryRead(body), packet => packet.Write),
        [PqAdmitAddFriend.RegistryId] = body => Replay.Of(PqAdmitAddFriend.TryRead(body), packet => packet.Write),
        [PrAdmitAddFriend.RegistryId] = body => Replay.Of(PrAdmitAddFriend.TryRead(body), packet => packet.Write),
        [PqDelFriend.RegistryId] = body => Replay.Of(PqDelFriend.TryRead(body), packet => packet.Write),
        [PrDelFriend.RegistryId] = body => Replay.Of(PrDelFriend.TryRead(body), packet => packet.Write),
        [PqBlockFriend.RegistryId] = body => Replay.Of(PqBlockFriend.TryRead(body), packet => packet.Write),
        [PrBlockFriend.RegistryId] = body => Replay.Of(PrBlockFriend.TryRead(body), packet => packet.Write),
        [PqMyStateChange.RegistryId] = body => Replay.Of(PqMyStateChange.TryRead(body), packet => packet.Write),
        [PrMyStateChange.RegistryId] = body => Replay.Of(PrMyStateChange.TryRead(body), packet => packet.Write),
        [PcGameAgentList.RegistryId] = body => Replay.Of(PcGameAgentList.TryRead(body), packet => packet.Write),
        [PqLoginAgent.RegistryId] = body => Replay.Of(PqLoginAgent.TryRead(body), packet => packet.Write),
        [PrLoginAgent.RegistryId] = body => Replay.Of(PrLoginAgent.TryRead(body), packet => packet.Write),
        [PqUserInfo.RegistryId] = body => Replay.Of(PqUserInfo.TryRead(body), packet => packet.Write),
        [PrUserInfo.RegistryId] = body => Replay.Of(PrUserInfo.TryRead(body), packet => packet.Write),
        [PqSoulMateAddSoulMate.RegistryId] = body => Replay.Of(PqSoulMateAddSoulMate.TryRead(body), packet => packet.Write),
        [PrSoulMateAddSoulMate.RegistryId] = body => Replay.Of(PrSoulMateAddSoulMate.TryRead(body), packet => packet.Write),
        [PcSoulMateRequestedAddSoulMate.RegistryId] = body => Replay.Of(PcSoulMateRequestedAddSoulMate.TryRead(body), packet => packet.Write),
        [PrSoulMateRequestedAddSoulMate.RegistryId] = body => Replay.Of(PrSoulMateRequestedAddSoulMate.TryRead(body), packet => packet.Write),
        [PcSoulMateResultAddSoulMate.RegistryId] = body => Replay.Of(PcSoulMateResultAddSoulMate.TryRead(body), packet => packet.Write),
        [PcSoulMateAddSoulMate.RegistryId] = body => Replay.Of(PcSoulMateAddSoulMate.TryRead(body), packet => packet.Write),
        [PqSoulMateDelSoulMate.RegistryId] = body => Replay.Of(PqSoulMateDelSoulMate.TryRead(body), packet => packet.Write),
        [PcSoulMateDelSoulMate.RegistryId] = body => Replay.Of(PcSoulMateDelSoulMate.TryRead(body), packet => packet.Write),
        [PcSoulMateTellLogInOut.RegistryId] = body => Replay.Of(PcSoulMateTellLogInOut.TryRead(body), packet => packet.Write),
        [PcSoulMateUpdateMateInfo.RegistryId] = body => Replay.Of(PcSoulMateUpdateMateInfo.TryRead(body), packet => packet.Write),
        [PcSoulMateUpdateBonusSetting.RegistryId] = body => Replay.Of(PcSoulMateUpdateBonusSetting.TryRead(body), packet => packet.Write),
        [PcSoulMateUpdateSoulPoint.RegistryId] = body => Replay.Of(PcSoulMateUpdateSoulPoint.TryRead(body), packet => packet.Write),
        [PqMakeGuild.RegistryId] = body => Replay.Of(PqMakeGuild.TryRead(body), packet => packet.Write),
        [PrMakeGuild.RegistryId] = body => Replay.Of(PrMakeGuild.TryRead(body), packet => packet.Write),
        [PqInvitingGuild.RegistryId] = body => Replay.Of(PqInvitingGuild.TryRead(body), packet => packet.Write),
        [PrInvitingGuild.RegistryId] = body => Replay.Of(PrInvitingGuild.TryRead(body), packet => packet.Write),
        [PcInvitingGuild.RegistryId] = body => Replay.Of(PcInvitingGuild.TryRead(body), packet => packet.Write),
        [PaInvitingGuild.RegistryId] = body => Replay.Of(PaInvitingGuild.TryRead(body), packet => packet.Write),
        [PcInvitedGuild.RegistryId] = body => Replay.Of(PcInvitedGuild.TryRead(body), packet => packet.Write),
        [PqQuitGuild.RegistryId] = body => Replay.Of(PqQuitGuild.TryRead(body), packet => packet.Write),
        [PrQuitGuild.RegistryId] = body => Replay.Of(PrQuitGuild.TryRead(body), packet => packet.Write),
        [PqSetGuildMaster.RegistryId] = body => Replay.Of(PqSetGuildMaster.TryRead(body), packet => packet.Write),
        [PrSetGuildMaster.RegistryId] = body => Replay.Of(PrSetGuildMaster.TryRead(body), packet => packet.Write),
        [PqGuildMemberGrade.RegistryId] = body => Replay.Of(PqGuildMemberGrade.TryRead(body), packet => packet.Write),
        [PrGuildMemberGrade.RegistryId] = body => Replay.Of(PrGuildMemberGrade.TryRead(body), packet => packet.Write),
        [PqSetGuildMessage.RegistryId] = body => Replay.Of(PqSetGuildMessage.TryRead(body), packet => packet.Write),
        [PrSetGuildMessage.RegistryId] = body => Replay.Of(PrSetGuildMessage.TryRead(body), packet => packet.Write),
        [PcUpdateGuild.RegistryId] = body => Replay.Of(PcUpdateGuild.TryRead(body), packet => packet.Write),
        [PcUpdateGuildMessage.RegistryId] = body => Replay.Of(PcUpdateGuildMessage.TryRead(body), packet => packet.Write),
        [PcUpdateGuildRank.RegistryId] = body => Replay.Of(PcUpdateGuildRank.TryRead(body), packet => packet.Write),
        [PcNotifyConnect.RegistryId] = body => Replay.Of(PcNotifyConnect.TryRead(body), packet => packet.Write),
        [PcNotifyChange.RegistryId] = body => Replay.Of(PcNotifyChange.TryRead(body), packet => packet.Write),
        [PcAffectGP.RegistryId] = body => Replay.Of(PcAffectGP.TryRead(body), packet => packet.Write),
        [PcFriendLevelUpdate.RegistryId] = body => Replay.Of(PcFriendLevelUpdate.TryRead(body), packet => packet.Write),
        [PqRankingTotal.RegistryId] = body => Replay.Of(PqRankingTotal.TryRead(body), packet => packet.Write),
        [PrRankingTotal.RegistryId] = body => Replay.Of(PrRankingTotal.TryRead(body), packet => packet.Write),
        [PqGetUserRank.RegistryId] = body => Replay.Of(PqGetUserRank.TryRead(body), packet => packet.Write),
        [PrGetUserRank.RegistryId] = body => Replay.Of(PrGetUserRank.TryRead(body), packet => packet.Write),
        [PqGetUserRanking.RegistryId] = body => Replay.Of(PqGetUserRanking.TryRead(body), packet => packet.Write),
        [PrGetUserRanking.RegistryId] = body => Replay.Of(PrGetUserRanking.TryRead(body), packet => packet.Write),
        [PqUserRankingSearch.RegistryId] = body => Replay.Of(PqUserRankingSearch.TryRead(body), packet => packet.Write),
        [PrUserRankingSearch.RegistryId] = body => Replay.Of(PrUserRankingSearch.TryRead(body), packet => packet.Write),
        [PrTeamRankingSearch.RegistryId] = body => Replay.Of(PrTeamRankingSearch.TryRead(body), packet => packet.Write),
        [PqRankUserInfo.RegistryId] = body => Replay.Of(PqRankUserInfo.TryRead(body), packet => packet.Write),
        [PrRankUserInfo.RegistryId] = body => Replay.Of(PrRankUserInfo.TryRead(body), packet => packet.Write),
        [PcTutorialFinished.RegistryId] = body => Replay.Of(PcTutorialFinished.TryRead(body), packet => packet.Write),
        [PcGamePlayNotifyEatItem.RegistryId] = body => Replay.Of(PcGamePlayNotifyEatItem.TryRead(body), packet => packet.Write),
        [PcGamePlaySetGhostPos.RegistryId] = body => Replay.Of(PcGamePlaySetGhostPos.TryRead(body), packet => packet.Write),
        [PcNotifyPlayableTime.RegistryId] = body => Replay.Of(PcNotifyPlayableTime.TryRead(body), packet => packet.Write),
        [PcPlayableTimeCtrl.RegistryId] = body => Replay.Of(PcPlayableTimeCtrl.TryRead(body), packet => packet.Write),
        [PcResetPlayableTime.RegistryId] = body => Replay.Of(PcResetPlayableTime.TryRead(body), packet => packet.Write),
        [PqGameSessionCreate.RegistryId] = body => Replay.Of(PqGameSessionCreate.TryRead(body), packet => packet.Write),
        [PqGameSessionEnter.RegistryId] = body => Replay.Of(PqGameSessionEnter.TryRead(body), packet => packet.Write),
        [PqGameSessionQuickJoin.RegistryId] = body => Replay.Of(PqGameSessionQuickJoin.TryRead(body), packet => packet.Write),
        [PqGameSessionLeave.RegistryId] = body => Replay.Of(PqGameSessionLeave.TryRead(body), packet => packet.Write),
        [PcGameSessionInit.RegistryId] = body => Replay.Of(PcGameSessionInit.TryRead(body), packet => packet.Write),
        [PrGameSessionCreateFail.RegistryId] = body => Replay.Of(PrGameSessionCreateFail.TryRead(body), packet => packet.Write),
        [PrGameSessionEnterFail.RegistryId] = body => Replay.Of(PrGameSessionEnterFail.TryRead(body), packet => packet.Write),
        [PrGameSessionQuickJoinFail.RegistryId] = body => Replay.Of(PrGameSessionQuickJoinFail.TryRead(body), packet => packet.Write),
        [PrGameSessionLeave.RegistryId] = body => Replay.Of(PrGameSessionLeave.TryRead(body), packet => packet.Write),
        [PcGameSessionUpdateSlot.RegistryId] = body => Replay.Of(PcGameSessionUpdateSlot.TryRead(body), packet => packet.Write),
        [PcGameSessionUpdateOption.RegistryId] = body => Replay.Of(PcGameSessionUpdateOption.TryRead(body), packet => packet.Write),
        [PcGameSessionReady.RegistryId] = body => Replay.Of(PcGameSessionReady.TryRead(body), packet => packet.Write),
        [PqGameSessionReady.RegistryId] = body => Replay.Of(PqGameSessionReady.TryRead(body), packet => packet.Write),
        [PqGameSessionChangeTeam.RegistryId] = body => Replay.Of(PqGameSessionChangeTeam.TryRead(body), packet => packet.Write),
        [PcGameSessionChangeTeam.RegistryId] = body => Replay.Of(PcGameSessionChangeTeam.TryRead(body), packet => packet.Write),
        [PqGameSessionChangeWeapon.RegistryId] = body => Replay.Of(PqGameSessionChangeWeapon.TryRead(body), packet => packet.Write),
        [PcGameSessionUpdateRoomGrade.RegistryId] = body => Replay.Of(PcGameSessionUpdateRoomGrade.TryRead(body), packet => packet.Write),
        [PcGameSessionChangeWeapon.RegistryId] = body => Replay.Of(PcGameSessionChangeWeapon.TryRead(body), packet => packet.Write),
        [PqGameSessionChangeGameOption.RegistryId] = body => Replay.Of(PqGameSessionChangeGameOption.TryRead(body), packet => packet.Write),
        [PcGameSessionChangeGameOption.RegistryId] = body => Replay.Of(PcGameSessionChangeGameOption.TryRead(body), packet => packet.Write),
        [PqGameSessionOpenCloseSlot.RegistryId] = body => Replay.Of(PqGameSessionOpenCloseSlot.TryRead(body), packet => packet.Write),
        [PcGameSessionOpenCloseSlot.RegistryId] = body => Replay.Of(PcGameSessionOpenCloseSlot.TryRead(body), packet => packet.Write),
        [PqGameSessionUserExpel.RegistryId] = body => Replay.Of(PqGameSessionUserExpel.TryRead(body), packet => packet.Write),
        [PcGameSessionUserExpel.RegistryId] = body => Replay.Of(PcGameSessionUserExpel.TryRead(body), packet => packet.Write),
        [PqGameSessionChiefDecision.RegistryId] = body => Replay.Of(PqGameSessionChiefDecision.TryRead(body), packet => packet.Write),
        [PcGameSessionChiefDecision.RegistryId] = body => Replay.Of(PcGameSessionChiefDecision.TryRead(body), packet => packet.Write),
        [PqGameSessionChallengeChief.RegistryId] = body => Replay.Of(PqGameSessionChallengeChief.TryRead(body), packet => packet.Write),
        [PcGameSessionChallengeChief.RegistryId] = body => Replay.Of(PcGameSessionChallengeChief.TryRead(body), packet => packet.Write),
        [PqGameSessionCancelChief.RegistryId] = body => Replay.Of(PqGameSessionCancelChief.TryRead(body), packet => packet.Write),
        [PcGameSessionCancelChief.RegistryId] = body => Replay.Of(PcGameSessionCancelChief.TryRead(body), packet => packet.Write),
        [PcGameSessionFailChallengeChief.RegistryId] = body => Replay.Of(PcGameSessionFailChallengeChief.TryRead(body), packet => packet.Write),
        [PcLobbyUpdateRoomList.RegistryId] = body => Replay.Of(PcLobbyUpdateRoomList.TryRead(body), packet => packet.Write),
        [PqLobbyViewRoomSimpleInfo.RegistryId] = body => Replay.Of(PqLobbyViewRoomSimpleInfo.TryRead(body), packet => packet.Write),
        [PrLobbyViewRoomSimpleInfo.RegistryId] = body => Replay.Of(PrLobbyViewRoomSimpleInfo.TryRead(body), packet => packet.Write),
        [PqGameSessionStartGame.RegistryId] = body => Replay.Of(PqGameSessionStartGame.TryRead(body), packet => packet.Write),
        [PcGameSessionStartGame.RegistryId] = body => Replay.Of(PcGameSessionStartGame.TryRead(body), packet => packet.Write),
        [PqGameSessionReportEnemies.RegistryId] = body => Replay.Of(PqGameSessionReportEnemies.TryRead(body), packet => packet.Write),
        [PcGamePlayLoadingDone.RegistryId] = body => Replay.Of(PcGamePlayLoadingDone.TryRead(body), packet => packet.Write),
        [PqGameSessionStartMissionLevel.RegistryId] = body => Replay.Of(PqGameSessionStartMissionLevel.TryRead(body), packet => packet.Write),
        [PcGameSessionStartMissionLevel.RegistryId] = body => Replay.Of(PcGameSessionStartMissionLevel.TryRead(body), packet => packet.Write),
        [PqGameSessionMissionLevelReady.RegistryId] = body => Replay.Of(PqGameSessionMissionLevelReady.TryRead(body), packet => packet.Write),
        [PqGameSessionStartMissionEnemyTurn.RegistryId] = body => Replay.Of(PqGameSessionStartMissionEnemyTurn.TryRead(body), packet => packet.Write),
        [PcGameSessionFinishMissionEnemyTurn.RegistryId] = body => Replay.Of(PcGameSessionFinishMissionEnemyTurn.TryRead(body), packet => packet.Write),
        [PcGamePlayTurnStart.RegistryId] = body => Replay.Of(PcGamePlayTurnStart.TryRead(body), packet => packet.Write),
        [PcGamePlayGiveUp.RegistryId] = body => Replay.Of(PcGamePlayGiveUp.TryRead(body), packet => packet.Write),
        [PcGamePlayLeaveUser.RegistryId] = body => Replay.Of(PcGamePlayLeaveUser.TryRead(body), packet => packet.Write),
        [PcGamePlayScenario.RegistryId] = body => Replay.Of(PcGamePlayScenario.TryRead(body), packet => packet.Write),
        [PcGamePlayEndScenario.RegistryId] = body => Replay.Of(PcGamePlayEndScenario.TryRead(body), packet => packet.Write),
        [PcGamePlayTurnEnd.RegistryId] = body => Replay.Of(PcGamePlayTurnEnd.TryRead(body), packet => packet.Write),
        [PcGamePlayPassTurn.RegistryId] = body => Replay.Of(PcGamePlayPassTurn.TryRead(body), packet => packet.Write),
        [PcGamePlayMove.RegistryId] = body => Replay.Of(PcGamePlayMove.TryRead(body), packet => packet.Write),
        [PcGamePlaySetPos.RegistryId] = body => Replay.Of(PcGamePlaySetPos.TryRead(body), packet => packet.Write),
        [PcGamePlayDeathByDrop.RegistryId] = body => Replay.Of(PcGamePlayDeathByDrop.TryRead(body), packet => packet.Write),
        [PqGamePlayMakeGhost.RegistryId] = body => Replay.Of(PqGamePlayMakeGhost.TryRead(body), packet => packet.Write),
        [PcGamePlayMakeGhost.RegistryId] = body => Replay.Of(PcGamePlayMakeGhost.TryRead(body), packet => packet.Write),
        [PcGamePlayUseItem.RegistryId] = body => Replay.Of(PcGamePlayUseItem.TryRead(body), packet => packet.Write),
        [PcGamePlaySpendItem.RegistryId] = body => Replay.Of(PcGamePlaySpendItem.TryRead(body), packet => packet.Write),
        [PcGamePlayForsakeItem.RegistryId] = body => Replay.Of(PcGamePlayForsakeItem.TryRead(body), packet => packet.Write),
        [PcGamePlayForsakeActiveItem.RegistryId] = body => Replay.Of(PcGamePlayForsakeActiveItem.TryRead(body), packet => packet.Write),
        [PcGamePlayEatItemBox.RegistryId] = body => Replay.Of(PcGamePlayEatItemBox.TryRead(body), packet => packet.Write),
        [PcGamePlayEatBonusItem.RegistryId] = body => Replay.Of(PcGamePlayEatBonusItem.TryRead(body), packet => packet.Write),
        [PcGamePlaySetGhostTarget.RegistryId] = body => Replay.Of(PcGamePlaySetGhostTarget.TryRead(body), packet => packet.Write),
        [PcGameSessionEndGame.RegistryId] = body => Replay.Of(PcGameSessionEndGame.TryRead(body), packet => packet.Write),
        [PcResultSetReward.RegistryId] = body => Replay.Of(PcResultSetReward.TryRead(body), packet => packet.Write),
        [PqResultRandSelect.RegistryId] = body => Replay.Of(PqResultRandSelect.TryRead(body), packet => packet.Write),
        [PqResultSelectCard.RegistryId] = body => Replay.Of(PqResultSelectCard.TryRead(body), packet => packet.Write),
        [PrResultSelectCard.RegistryId] = body => Replay.Of(PrResultSelectCard.TryRead(body), packet => packet.Write),
        [PrResultAlreadyOpend.RegistryId] = body => Replay.Of(PrResultAlreadyOpend.TryRead(body), packet => packet.Write),
    };

    // A room and an integrity report from invented values whose bytes differ field to
    // field, for the bodies below.
    private static readonly GameSessionInfo InventedRoom = new(
        0x0A0B, RoomStatus.Playing, 0x03, "Phòng", GameType.TeamGame, GameMode.CaptainItems, ChanceMode.Bonus, 0x05, 0x06, "mk", 0x0C0D);

    private static readonly IntegrityReport InventedIntegrity = new(0x11223344, 0x55667788, 0x99, 0xAABBCCDD, 0x0E0F1011, 0x12131415);

    // An inventory holding two items, one with an ability and a bonus and never to expire, and an item attached to
    // a letter, from invented values whose bytes differ field to field.
    private static readonly Inventory InventedInventory = new(0x41424344, 0x45, 0x46,
    [
        new InventoryItem(0x0102030405060708, 0x09, 0x0A0B0C0D, 0x0E0F, 0x10, new GameDateTime(0x1112_1314), 0x1516, 0x1718, 0x191A),
        new InventoryItem(0x2122232425262728, 0x29, 0x2A2B2C2D, 0x2E2F, 0x30, GameDateTime.Never, 0x3132, 0x3334, 0x3536,
            new OptionList([new ItemOption(0x21, 7.5f), new ItemOption(0x65, -2.25f)])),
    ]);

    private static readonly MailAttachItem InventedItemAttachment = new(0x21222324, 0x25262728, 0x292A2B2C, 0x2D2E, 0x2F30, 0x3132, 0x3334, 0x3536);

    // A bingo card with two cells, from invented values whose bytes differ field to field.
    private static readonly BingoRewardDef InventedBingoReward = new(
        BingoRewardKind.Experience, 0x11121314, 0x15161718, 0x191A1B1C, 0x1D1E1F20, 0x21222324, 0x25262728, 0x292A, new GameDateTime(0x2B2C2D2E));

    private static readonly BingoCardDetail InventedBingoDetail = new(0x01020304, InventedBingoReward,
    [
        new BingoCell(0x3132333435363738, 0x01, 0x393A3B3C, 0x3D3E3F40, 0x41, 0x42, false),
        new BingoCell(0x5152535455565758, 0x02, 0x595A5B5C, 0x5D5E5F60, 0x61, 0x62, true),
    ]);

    // A quest with both kinds of reward list and an objective of each kind.
    private static readonly QuestInfo InventedQuest = new(
        0x06070809, "Đồng đội", 0x0A, true, "Cùng chơi", 0x0B0C, 0x0D0E0F10, 0x11,
        [new QuestReward(QuestRewardKind.Gold, 0x12131415, 0x1617, new GameDateTime(0x18191A1B), Gender.Unspecified)],
        [new QuestReward(QuestRewardKind.Item, 0x1C1D1E1F, 0x2021, new GameDateTime(0x22232425), Gender.Female)],
        [
            new QOjtParamGameMap(0x26, 0x27, 0x2829, 0x2A2B, 0x2C2D2E2F, true, 202),
            new QOjtParamGameWeapon(0x30, 0x31, 0x3233, 0x3435, 0x36373839, false, 0x3A3B),
            new QOjtParamGameType(0x3C, 0x3D, 0x3E3F, 0x4041, 0x42434445, true, QOjtParamGameType.AnyMode, 0x04),
            new QOjtParamEmotion(0x46, 0x47, 0x4849, 0x4A4B, 0x4C4D4E4F, 0x5051, QuestEmotion.Smile, 0x5253),
            new QOjtParamFriend(0x54, 0x55, 0x5657, 0x5859, 0x5A5B5C5D, PlayWithCondition.Character, 0x5E5F6061),
            new QOjtParamEatItemBox(0x62, 0x63, 0x6465, 0x6667, 0x68696A6B, ItemBoxCatch.CardGame),
            new QOjtParamKillEnemy(0x6C, 0x6D, 0x6E6F, 0x7071, 0x72737475),
            new QOjtParamGuildPoint(0x76, 0x77, 0x7879, 0x7A7B, 0x7C7D7E7F),
            new QOjtParamAchieveLevel(0x80, 0x81, 0x8283, 0x8485, 0x86878889, 0x8A8B8C8D),
        ],
        0x8E);

    // Classes the client registers that the contract's table leaves out, by name, each with
    // the id its name gives, written out so that a changed name still shows.
    private static readonly Dictionary<string, uint> MissingFromTheContract = new()
    {
        ["PcGameSession_UpdateRoomGrade"] = 0xA7D20B53,
    };

    // Codecs for packets no recorded session carries, built from the client's own reader.
    // Each has a body written from invented values, whose bytes differ field to field, so
    // that the declared layout still checks where the codec puts each field.
    private static readonly Dictionary<uint, byte[]> Unrecorded = new()
    {
        [PcUpdateMail.RegistryId] = Written(new PcUpdateMail(1, 1, 1,
            [new MailInfo(0x01020304, 0x05060708, "System", MailKind.System, "Gold", "Reward", 1, MailState.Unread,
                [new MailAttachGold(0x11121314, 0, 0x15161718), InventedItemAttachment])])),
        [PcAddBingoCard.RegistryId] = Written(new PcAddBingoCard(0x01, new BingoCard(0x02030405, 0x06070809), InventedBingoDetail)),
        [QcStart.RegistryId] = Written(new QcStart(0x01, 0x02030405, InventedQuest)),
        [QcObjectiveUpdate.RegistryId] = Written(new QcObjectiveUpdate(0x01, 0x02030405, 0x06070809, 0x0A0B, 0x0C0D0E0F, 0x10111213)),
        [QcComplete.RegistryId] = Written(new QcComplete(0x01, 0x02030405)),
        [PrFirstPacket.RegistryId] = Written(new PrFirstPacket(0x11, new GameDateTime(0x44332211), 0x01)),
        [PcUpdateInventory.RegistryId] = Written(new PcUpdateInventory(0x01, InventedInventory)),
        [PcUploadWebImage.RegistryId] = Written(new PcUploadWebImage(0x44332211, [0x55, 0x66, 0x77])),
        [PcLobbyUpdateUserList.RegistryId] = Written(PcLobbyUpdateUserList.Removing([0x44332211, 0x88776655])),
        [PcChatError.RegistryId] = Written(new PcChatError(ChatError.NoSuchUser)),
        [PqAdmitAddFriend.RegistryId] = Written(new PqAdmitAddFriend(0x44332211, "Rồng")),
        [PcSoulMateRequestedAddSoulMate.RegistryId] = Written(new PcSoulMateRequestedAddSoulMate(0x44332211, "Rồng")),
        [PcSoulMateTellLogInOut.RegistryId] = Written(new PcSoulMateTellLogInOut(0x44332211, "Lobby", "Aux", true)),
        [PcSoulMateUpdateMateInfo.RegistryId] = Written(new PcSoulMateUpdateMateInfo(
            new SoulMateInfo(0x01020304, 0x0506, "Kimi", new GameDateTime(0x0708090A), 0x11121314, 0x15161718, "Stage"), "Lobby", 2)),
        [PcSoulMateUpdateSoulPoint.RegistryId] = Written(new PcSoulMateUpdateSoulPoint(0x44332211, 0x88776655)),
        [PcAffectGP.RegistryId] = Written(new PcAffectGP(0x11, 0x55443322)),
        [PcFriendLevelUpdate.RegistryId] = Written(new PcFriendLevelUpdate(0x44332211, 0x88776655, LevelUpdateList.Guild)),
        [PrTeamRankingSearch.RegistryId] = Written(new PrTeamRankingSearch(RankingSearchResult.NotFound, 0x11)),
        [PrGameSessionCreateFail.RegistryId] = Written(new PrGameSessionCreateFail(CreateRefusal.Refused)),
        [PrGameSessionEnterFail.RegistryId] = Written(new PrGameSessionEnterFail(EnterRefusal.WrongPassword)),
        [PrGameSessionQuickJoinFail.RegistryId] = Written(new PrGameSessionQuickJoinFail()),
        [PcGameSessionUpdateRoomGrade.RegistryId] = Written(new PcGameSessionUpdateRoomGrade(0x11)),
        [PcGameSessionUpdateOption.RegistryId] = Written(new PcGameSessionUpdateOption(new GameSessionOption(0x44332211, 0x88776655))),
        [PcLobbyUpdateRoomList.RegistryId] = Written(new PcLobbyUpdateRoomList(
            [GameSessionInfoPack.Listing(InventedRoom), GameSessionInfoPack.Removal(0x1112), GameSessionInfoPack.Listing(InventedRoom with { Password = null })])),
        [PcGamePlayLeaveUser.RegistryId] = Written(new PcGamePlayLeaveUser(0x05)),
        [PcGameSessionFailChallengeChief.RegistryId] = Written(new PcGameSessionFailChallengeChief(0x44332211)),
        [PqGameSessionStartMissionEnemyTurn.RegistryId] = Written(new PqGameSessionStartMissionEnemyTurn(0x44332211)),
    };

    // Recorded packets in shapes no recording shows, written from invented values so that
    // the declared layout checks those shapes too: every recorded room list is empty, every
    // recorded integrity report is zeros, and every recorded team change moves one
    // character, so no swap inside one could show.
    private static readonly byte[][] UnrecordedShapes =
    [
        // Every recorded guild has one member to a group, and every recorded member's level is 0.
        Written(new PcUpdateGuild(new GuildInfo(0x01020304, "Sao", "Chào", 0x05060708,
            [new GuildGroup(0x090A0B0C, "Chủ guild", GuildRights.HandOver | GuildRights.Invite), new GuildGroup(0x0D0E0F10, "Thành viên", GuildRights.Expel)],
            [new GuildMember(0x05060708, 0x090A0B0C, "Rồng", 0x11121314), new GuildMember(0x15161718, 0x0D0E0F10, "Kimi", 0x191A1B1C),
                new GuildMember(0x1D1E1F20, 0x0D0E0F10, "Mây", 0x21222324)]))),

        // The one recorded ranking has one character, whose place and level are both 1, with every
        // page and every change of place 0, and the one recorded search is by name and finds row 0.
        Written(new PrRankingTotal(RankingKind.Teams, 0x01020304)),
        Written(new PrGetUserRank(0x01020304, new UserRank(0x05060708, "Rồng", -0x090A0B0C, 0x0D0E0F10, 0x11121314, 0x15161718), 0x191A1B1C)),
        Written(new PqGetUserRanking(PqGetUserRanking.LastPage)),
        Written(new PrGetUserRanking(0x01020304,
            [new UserRank(0x05060708, "Rồng", -0x090A0B0C, 0x0D0E0F10, 0x11121314, 0x15161718), new UserRank(0x191A1B1C, "Kimi", 0x1D1E1F20, 0x21222324, 0x25262728, 0x292A2B2C)])),
        Written(new PqUserRankingSearch(RankingSearchBy.TeamPlace, 0x01020304, "Rồng")),
        Written(new PrUserRankingSearch(RankingSearchResult.NoSuchPlace, 0x09)),
        Written(new PrRankUserInfo(null, null, "Rồng", 0x41424344)),

        Written(new PqAcceptMail(1, 0x01020304, [new MailAttachGold(0x05060708, 0, 0x11121314)])),

        // Every recorded inventory is empty, nothing recorded has expired, every recorded
        // request names zeros where it can, and no recorded letter or claim carries an item.
        Written(new PqAcceptMail(1, 0x01020304, [InventedItemAttachment, new MailAttachGold(0x05060708, 0, 0x11121314)])),
        Written(new PrSelectCharacter([], [InventedInventory], [InventedInventory with { InventoryTypeId = 0x51525354 }], [], [0x01], [0x01])),
        Written(new PcExpiredItem(0x01, [new ExpiredItem(0x02030405, new GameDateTime(0x0607_0809)), new ExpiredItem(0x0A0B0C0D, GameDateTime.Never)])),
        Written(new PqUpdateExpiredInventory(0x01, 0x02030405)),
        Written(new PqMoveInventoryItem(0x01020304, 0x05060708, 0x090A0B0C0D0E0F10, 0x11, 0x12131415, 0x16171819, 0x1A, 0x1B1C1D1E)),
        Written(new PrMoveInventoryItem(0x01020304, 0x05060708)),
        Written(new PqDropInventoryItem(0x01020304, 0x05060708090A0B0C, 0x0D0E0F10, 0x11, 0x12131415)),
        Written(new PqUseInventoryItem(0x01, 0x0203040506070809, 0x0A0B0C0D, 0x0E0F1011, "Rồng")),
        Written(new PrUseInventoryItem(0x01, 0x02030405, UseItemResult.SoulPointsFull, "Rồng")),
        Written(new PqShopBuyItem(
            0x01,
            0x02030405,
            true,
            0x06070809,
            0x0A0B0C0D,
            new ShopBuyTarget(0x11121314, 0x15, 0x16171819, 0x1A1B, 0x1C1D, 0x1E1F),
            new ShopBuyTarget(0x21222324, ShopBuyTarget.NoPart, 0x26272829, 0x2A2B, 0x2C2D, 0x2E2F))),
        Written(new PrShopBuyItem(BuyStatus.NotEnoughCash, true, 0x01020304)),
        Written(new PcShopGiftItem(0x01, 0x02030405, "Kimi", 0x06070809, "Rồng", 0x0A0B0C0D, 0x0E0F1011, "Chúc mừng",
        [
            new GiftItem(0x11121314, 0x15161718, 0x191A1B1C, 0x1D1E, 0x1F20, 0x2122),
            new GiftItem(0x31323334, 0x35363738, 0x393A3B3C, 0x3D3E, 0x3F40, 0x4142),
        ])),
        Written(new PrShopGiftItem(GiftResult.LeagueItem)),

        // Every recorded fill and claim is refused, and every recorded card is for slot 0.
        Written(new PcSetBingoCardList(0x01, [new BingoCard(0x02030405, 0x06070809), new BingoCard(0x0A0B0C0D, 0x0E0F1011)], [InventedBingoDetail, InventedBingoDetail with { CardId = 0x71727374 }])),
        Written(new PqFillBingoCell(0x01, 0x02030405, 0x060708090A0B0C0D, 0x0E, 0x0F10111213141516, 0x1718191A, 0x1B1C1D1E)),
        Written(new PrFillBingoCell(0x01, 0x02, InventedBingoDetail)),
        Written(new PrFillBingoCell(0x01, 0x02, null)),
        Written(new PqRewardBingoCard(0x01, 0x02030405)),
        Written(new PrRewardBingoCard(0x01, 0x02030405, InventedBingoReward)),
        Written(new PqDeleteBingoCard(0x01, 0x02030405, true)),
        Written(new PrDeleteBingoCard(0x01, 0x02030405)),
        Written(new PrDeleteBingoCard(0x01, null)),
        Written(new PcQuestFriend(0x01, 0x02030405, PlayWithCondition.Character, 0x06070809)),
        Written(new PcLobbyInitRoomList([GameSessionInfoPack.Listing(InventedRoom), GameSessionInfoPack.Listing(InventedRoom with { RoomNumber = 0x1112, Password = null })])),
        Written(new PcFriendList(
        [
            new FriendInfo(0x01020304, 0x05060708, "Rồng", "Orchid", true, FriendStatus.Normal, 0x090A0B0C, "Lobby", false, 0x0D),
            new FriendInfo(0x11121314, 0x15161718, "Kimi", string.Empty, false, FriendStatus.Blocked, 0x191A1B1C, string.Empty, true, 0x1D),
        ])),
        Written(new PqLoginAgent(0x01020304, 0x11121314, 0x21222324, new ConnectionAddress(0x31323334, 0x4142))),
        Written(new PrUserInfo(null, null, "Rồng", 0x41424344)),
        Written(new PqGameSessionCreate(InventedRoom, InventedIntegrity)),
        Written(new PqGameSessionEnter(0x0A0B, "mk", InventedIntegrity)),
        Written(new PqGameSessionQuickJoin(PqGameSessionQuickJoin.AnyRoom, InventedIntegrity)),
        Written(new PcGameSessionChangeTeam(0x44332211, 2, 0, 1, 6, 7)),

        // Every recorded match start and turn start carries the same few values, most of
        // them 0, every list in a turn start is empty, and no recorded result row has a
        // bonus or a medal.
        Written(new PcGameSessionStartGame(
            0x0A0B,
            [
                new GameSlotPlayInfo(0x01, 0x02030405, -0x06070809, true, 0x0A0B0C0D, 0x0E0F1011, 0x12131415, 0x1617, 0x1819, 0x1A1B, 0x1C1D),
                new GameSlotPlayInfo(0x06, 0x22232425, 0x26272829, false, 0x2A2B2C2D, 0x2E2F3031, 0x32333435, 0x3637, 0x3839, 0x3A3B, 0x3C3D),
            ],
            0x3E3F4041,
            0x4243,
            [0x07, 0x05, 0x02],
            0x44454647)),
        Written(new PcGamePlayTurnStart(
            0x06,
            0x07,
            0x08090A0B,
            0x0C0D,
            0x0E,
            [0x0F10111213141516, 0x1718191A1B1C1D1E],
            [new GhostMove(0x02, 0x1F202122, -0x23242526, 0x27282930, 0x31323334)],
            [new HpUpdate(0x03, 0x35, -0x36373839), new HpUpdate(0x04, 0x3A, 0x3B3C3D3E)],
            0x3F404142,
            [0x43444546, 0x47484950, 0x51525354],
            0x5556)),
        Written(new PcGamePlayLoadingDone([new LoadedCharacter(0x04, 0x01020304, -0x05060708), new LoadedCharacter(0x05, 0x090A0B0C, 0x0D0E0F10)])),

        // The recorded shots hold no step, or only item boxes, and no effect, and no recorded
        // end of a turn carries a gauge change: a shot with a step of every kind, and effects.
        Written(new PcGamePlayScenario(
            0x01,
            0x02,
            new GameScenario(
                0x03,
                0x04,
                [
                    new GameScenarioCommand(0x05, 0x08, 0x06070809, 0x0A0B0C0D),
                    new GameScenarioCommandNormal(0x11, 0x0E, 0x12131415, 0x16171819, 0x1A1B1C1D, 0x1E1F2021),
                    new GameScenarioCommandWeapon(0x21, 0x02, 0x22232425, 0x26272829, 0x2A, 0x2B, 0x2C2D2E2F, -0x30313233, 0x34353637, 1.5f, 0x38),
                    new GameScenarioCommandGuided(0x41, 0x02, 0x42434445, 0x46474849, 0x4A, 0x4B, 0x4C4D4E4F, 0x50515253, 0x54555657, -0.25f, 0x58, 0x595A5B5C, -0x5D5E5F60),
                    new GameScenarioCommandFire(0x61, 0x00, 0x62636465, 0x66676869, 0x6A, 0x6B, 0x6C6D6E6F, 0x70717273, 0x74757677, 2f, 0x78, 0x797A, 0x7B, 0x7C7D7E7F, -0x01020304, 0x05060708, 0x090A0B0C, 0x0D, 0x0E0F),
                    new GameScenarioCommandDamage(0x64, 0x04, 0x11121314, 0x15161718, 0x191A1B1C, 0x1D1E1F20, 0x2122, 0x2324),
                    new GameScenarioCommandMakeItemBox(0x02, 0x0A, 0x25262728, 0x292A2B2C, 0x2D2E2F3031323334, -0x35363738, 0x393A3B3C),
                    new GameScenarioCommandEatItemBox(0x03, 0x0B, 0x3D3E3F40, 0x41424344, 0x4546474849505152, 0x5354, 0x55565758),
                    new GameScenarioCommandTeamGauge(0x04, 0x0C, 0x595A5B5C, 0x5D5E5F60, 0x61, 0x6263, 0x6465),
                    new GameScenarioCommandUseBonusGameItem(0x05, 0x0F, 0x66676869, 0x6A6B6C6D, 0x6E6F),
                ],
                [0x1112, 0x1314],
                [new WeaponEffect(0x00, 0.5f, -1.25f, 0x7172, 0x7374), new WeaponEffect(0x02, 20f, 0.75f, 0xFFFF, 0x7576)],
                0x1516,
                0x1718191A,
                [0x01, 0x02],
                0x1B1C1D1E),
            0x21222324,
            0x2526,
            InventedIntegrity)),
        Written(new PcGamePlayTurnEnd(0x02, 0x03040506, new GameScenarioCommandTeamGauge(0x04, 0x0C, 0x595A5B5C, 0x5D5E5F60, 0x61, 0x6263, 0x6465))),
        Written(new PqGameSessionStartMissionLevel(0x03, 0x04050607, 0x08090A0B, true)),
        Written(new PcGameSessionEndGame(
            new GameResult(
                2,
                [
                    new GameResultSlot(0x00, 0x0102, -0x03040506, [new ExpResult(0x0708, 0x090A0B0C, 0x0D0E0F10, 0x11121314)], 0x15161718, 0x19, 0x1A1B1C1D, 0.25f, 0x1E1F2021,
                        [new ResultBonus(0x22, 0x23242526, 0x2728292A), new ResultBonus(0x2B, 0x2C2D2E2F, 0x30313233)], 0x34, 0x35, 0x36, true, 0x37383940, 0x41424344),
                    .. Enumerable.Range(1, 7).Select(slot => GameResultSlot.Empty((byte)slot)),
                ],
                -0x45464748,
                0x494A4B4C),
            0x4D)),
        Written(new PcResultSetReward(
        [
            new GameRewardGold("Vàng", 0x01020304, 0x05060708, true, 0x090A0B0C),
            new GameRewardExp("Kinh nghiệm", 0x0D0E0F10, 0x11121314),
            .. Enumerable.Range(0, 6).Select(_ => new GameRewardGold("Empty", 0, 0, false, 0)),
        ])),

        // Every recorded item and ghost packet is for slot 0, with most of its values 0, no
        // recorded catch carries a gauge change, and no recorded spend spends more than one item.
        Written(new PcGamePlayUseItem(0x05, 0x02, 0x07, 0x08, 0x09, 0x0A0B)),
        Written(new PcGamePlaySpendItem(0x06, 0x01, 0x02, [new SpentItem(0x0304, 0x05), new SpentItem(0x0708, 0x09)])),
        Written(new PcGamePlayForsakeItem(0x04, 0x05, 0x0607)),
        Written(new PcGamePlayForsakeActiveItem(0x03, 0x01, 0x06, 0x07, 0x0809)),
        Written(new PcGamePlayEatItemBox(
            0x02,
            new GameScenarioCommandEatItemBox(0x03, 0x0B, 0x0C0D0E0F, 0x10111213, 0x1415161718191A1B, 0x1C1D, 0x1E1F2021),
            new GameScenarioCommandTeamGauge(0x04, 0x0C, 0x22232425, 0x26272829, 0x2A, 0x2B2C, 0x2D2E))),
        Written(new PcGamePlayEatBonusItem(
            0x05,
            new GameScenarioCommandEatItemBox(0x06, 0x0B, 0x31323334, 0x35363738, 0x393A3B3C3D3E3F40, 0x4142, 0x43444546),
            new GameScenarioCommandTeamGauge(0x07, 0x0C, 0x47484950, 0x51525354, 0x55, 0x5657, 0x5859))),
        Written(new PcGamePlaySetGhostTarget(0x02, -0x03040506, 0x0708090A)),
    ];

    [Fact]
    public void TheComputedIdOfEveryNameInTheRegistryIsTheIdItRecords()
    {
        Assert.SkipUnless(WireContract.Available, WireContract.Absence);

        var wrong = WireContract.Registry.Ids
            .Where(entry => RegistryIds.Of(entry.Key) != entry.Value)
            .Select(entry => entry.Key)
            .ToArray();

        Assert.Empty(wrong);
    }

    [Fact]
    public void EveryImplementedClassCarriesTheIdTheRegistryGivesIt()
    {
        Assert.SkipUnless(WireContract.Available, WireContract.Absence);

        // Once the contract has one, it is checked like the rest and leaves the list.
        Assert.DoesNotContain(MissingFromTheContract.Keys, WireContract.Registry.Ids.ContainsKey);

        var wrong = ImplementedClasses()
            .Where(implemented => !(WireContract.Registry.Ids.TryGetValue(implemented.WireName, out var id)
                                    || MissingFromTheContract.TryGetValue(implemented.WireName, out id))
                                  || id != implemented.RegistryId)
            .Select(implemented => implemented.WireName)
            .ToArray();

        Assert.Empty(wrong);
    }

    [Fact]
    public void EveryPacketCodecIsReplayed()
    {
        var unreplayed = ImplementedClasses()
            .Where(implemented => implemented.IsPacket && !Codecs.ContainsKey(implemented.RegistryId))
            .Select(implemented => implemented.WireName)
            .ToArray();

        Assert.Empty(unreplayed);
    }

    [Fact]
    public void EveryRecordedBodyOfAnImplementedPacketReadsAndWritesBackUnchanged()
    {
        Assert.SkipUnless(WireContract.Available, WireContract.Absence);

        var failures = new List<string>();
        var exercised = new HashSet<uint>();

        foreach (var (origin, body) in Bodies())
        {
            var id = LeadingId(body);
            if (!Codecs.TryGetValue(id, out var replay))
            {
                continue;
            }

            exercised.Add(id);

            // A scripted request is refused as recorded, and read as the client sends it.
            var request = ScriptedRequests.AsTheClientSendsIt(body, out var refusal);
            if (refusal != PacketError.None && replay(body).Error != refusal)
            {
                failures.Add($"{origin}: {NameOf(id)} should have refused the recorded request with {refusal}");
            }

            // So is a scripted answer, and read as the client reads it.
            if (ScriptedAnswers.IsScripted(body) && replay(body).Error != PacketError.WrongRegistryId)
            {
                failures.Add($"{origin}: {NameOf(id)} took an object the client does not read there");
            }

            var sent = ScriptedAnswers.AsTheClientReadsIt(request);
            var result = replay(sent);

            if (result.Error != PacketError.None)
            {
                failures.Add($"{origin}: {NameOf(id)} refused with {result.Error}");
            }
            else if (!result.Written.AsSpan().SequenceEqual(sent))
            {
                failures.Add($"{origin}: {NameOf(id)} wrote back different bytes");
            }
        }

        Assert.Empty(failures);

        var neverSeen = Codecs.Keys.Where(id => !exercised.Contains(id) && !Unrecorded.ContainsKey(id)).Select(NameOf).ToArray();
        Assert.True(neverSeen.Length == 0, "no recorded body to check: " + string.Join(", ", neverSeen));

        // Once a session records one, it is checked like the rest and leaves the list.
        var recorded = Unrecorded.Keys.Where(exercised.Contains).Select(NameOf).ToArray();
        Assert.True(recorded.Length == 0, "recorded after all, so no longer unrecorded: " + string.Join(", ", recorded));
    }

    [Fact]
    public void DeclaredLayoutsAgreeWithWhatTheCodecsRead()
    {
        Assert.SkipUnless(WireContract.Available, WireContract.Absence);

        // Every class, for the objects a packet holds, which are read by their own class's
        // layout; the packets checked are those whose own fields are declared.
        var classes = WireContract.Spec.Classes.ToDictionary(spec => spec.RegistryId);

        var failures = new List<string>();
        var written = Unrecorded.Values.Concat(UnrecordedShapes).Select(body => ("a written body", body));

        var bodies = Bodies()
            .Select(recorded => (recorded.Origin, ScriptedAnswers.AsTheClientReadsIt(ScriptedRequests.AsTheClientSendsIt(recorded.Body))));
        foreach (var (origin, body) in bodies.Concat(written))
        {
            var id = LeadingId(body);
            if (!Codecs.ContainsKey(id) || classes.GetValueOrDefault(id) is not { } spec
                || !(spec.Fields.Count > 0 || DeclaredLayout.HasClientLayout(spec.WireName)))
            {
                continue;
            }

            failures.AddRange(DeclaredLayout.Mismatches(body, Decode(id, body), classes)
                .Select(mismatch => $"{origin}: {mismatch}"));
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void EveryRecordedHandshakeCarriesThatConnectionsKeys()
    {
        Assert.SkipUnless(WireContract.Available, WireContract.Absence);

        // A session can hold several connections, a reconnection for one, each with
        // its own keys. Each greeting is checked against the keys of its own exchange.
        var handshakes = WireContract.Sessions
            .SelectMany(session => session.Exchanges
                .Where(exchange => exchange.Crypto is not null)
                .Select(exchange => (session.Origin, Keys: exchange.Crypto!, exchange.Frames)))
            .ToArray();

        Assert.NotEmpty(handshakes);

        foreach (var (origin, keys, frames) in handshakes)
        {
            var greeting = Assert.Single(frames, frame => LeadingId(frame.Body()) == PcFirstAccept.RegistryId);
            Assert.False(greeting.Encrypted, $"{origin}: the greeting must travel unencrypted");

            var read = PcFirstAccept.TryRead(greeting.Body());
            Assert.True(read.Succeeded, $"{origin}: {read.Error}");
            Assert.Equal(new PcFirstAccept(keys.FirstSeed, keys.SecondSeed, keys.Shift), read.Packet);

            // The values must be ones this server would also accept: never the seed
            // that switches encryption off.
            var accepted = new HandshakeKeys(read.Packet.Seed1, read.Packet.Seed2, read.Packet.Shift);
            Assert.NotEqual(OpenTaanCipher.PlaintextSeed, accepted.BaseSeed);
        }
    }

    private static IEnumerable<(string Origin, byte[] Body)> Bodies()
    {
        foreach (var session in WireContract.Sessions)
        {
            foreach (var exchange in session.Exchanges)
            {
                if (exchange.Inbound is { } inbound)
                {
                    yield return (session.Origin, Convert.FromHexString(inbound));
                }

                foreach (var frame in exchange.Frames)
                {
                    yield return (session.Origin, frame.Body());
                }
            }
        }
    }

    // The packets whose layout the contract declares, decoded for comparison with it.
    private static readonly Dictionary<uint, Func<byte[], object?>> Decoders = new()
    {
        [PcFirstAccept.RegistryId] = body => PcFirstAccept.TryRead(body).Packet,
        [PcTutorialFinished.RegistryId] = body => PcTutorialFinished.TryRead(body).Packet,
        [PcGamePlayNotifyEatItem.RegistryId] = body => PcGamePlayNotifyEatItem.TryRead(body).Packet,
        [PcGamePlaySetGhostPos.RegistryId] = body => PcGamePlaySetGhostPos.TryRead(body).Packet,
        [PcNotifyPlayableTime.RegistryId] = body => PcNotifyPlayableTime.TryRead(body).Packet,
        [PcPlayableTimeCtrl.RegistryId] = body => PcPlayableTimeCtrl.TryRead(body).Packet,
        [PcResetPlayableTime.RegistryId] = body => PcResetPlayableTime.TryRead(body).Packet,
        [PrCheckAccount.RegistryId] = body => PrCheckAccount.TryRead(body).Packet,
        [PrCreateAccount.RegistryId] = body => PrCreateAccount.TryRead(body).Packet,
        [PrExistCharacter.RegistryId] = body => PrExistCharacter.TryRead(body).Packet,
        [PrFirstPacket.RegistryId] = body => PrFirstPacket.TryRead(body).Packet,
        [PrConfirmName.RegistryId] = body => PrConfirmName.TryRead(body).Packet,
        [PrSelectCharacter.RegistryId] = body => PrSelectCharacter.TryRead(body).Packet,
        [PcUpdateCash.RegistryId] = body => PcUpdateCash.TryRead(body).Packet,
        [PqSendMail.RegistryId] = body => PqSendMail.TryRead(body).Packet,
        [PrSendMail.RegistryId] = body => PrSendMail.TryRead(body).Packet,
        [PqSetMailState.RegistryId] = body => PqSetMailState.TryRead(body).Packet,
        [PrSetMailState.RegistryId] = body => PrSetMailState.TryRead(body).Packet,
        [PqAcceptMail.RegistryId] = body => PqAcceptMail.TryRead(body).Packet,
        [PrAcceptMail.RegistryId] = body => PrAcceptMail.TryRead(body).Packet,
        [PcUpdateInventory.RegistryId] = body => PcUpdateInventory.TryRead(body).Packet,
        [PqUpdateExpiredInventory.RegistryId] = body => PqUpdateExpiredInventory.TryRead(body).Packet,
        [PcExpiredItem.RegistryId] = body => PcExpiredItem.TryRead(body).Packet,
        [PqMoveInventoryItem.RegistryId] = body => PqMoveInventoryItem.TryRead(body).Packet,
        [PrMoveInventoryItem.RegistryId] = body => PrMoveInventoryItem.TryRead(body).Packet,
        [PqDropInventoryItem.RegistryId] = body => PqDropInventoryItem.TryRead(body).Packet,
        [PrDropInventoryItem.RegistryId] = body => PrDropInventoryItem.TryRead(body).Packet,
        [PqUseInventoryItem.RegistryId] = body => PqUseInventoryItem.TryRead(body).Packet,
        [PrUseInventoryItem.RegistryId] = body => PrUseInventoryItem.TryRead(body).Packet,
        [PqShopBuyItem.RegistryId] = body => PqShopBuyItem.TryRead(body).Packet,
        [PrShopBuyItem.RegistryId] = body => PrShopBuyItem.TryRead(body).Packet,
        [PcShopGiftItem.RegistryId] = body => PcShopGiftItem.TryRead(body).Packet,
        [PrShopGiftItem.RegistryId] = body => PrShopGiftItem.TryRead(body).Packet,
        [PcSetBingoCardList.RegistryId] = body => PcSetBingoCardList.TryRead(body).Packet,
        [PcAddBingoCard.RegistryId] = body => PcAddBingoCard.TryRead(body).Packet,
        [PqFillBingoCell.RegistryId] = body => PqFillBingoCell.TryRead(body).Packet,
        [PrFillBingoCell.RegistryId] = body => PrFillBingoCell.TryRead(body).Packet,
        [PqRewardBingoCard.RegistryId] = body => PqRewardBingoCard.TryRead(body).Packet,
        [PrRewardBingoCard.RegistryId] = body => PrRewardBingoCard.TryRead(body).Packet,
        [PqDeleteBingoCard.RegistryId] = body => PqDeleteBingoCard.TryRead(body).Packet,
        [PrDeleteBingoCard.RegistryId] = body => PrDeleteBingoCard.TryRead(body).Packet,
        [PcUpdateQuestList.RegistryId] = body => PcUpdateQuestList.TryRead(body).Packet,
        [QcStart.RegistryId] = body => QcStart.TryRead(body).Packet,
        [QcObjectiveUpdate.RegistryId] = body => QcObjectiveUpdate.TryRead(body).Packet,
        [QcComplete.RegistryId] = body => QcComplete.TryRead(body).Packet,
        [QqReward.RegistryId] = body => QqReward.TryRead(body).Packet,
        [QrReward.RegistryId] = body => QrReward.TryRead(body).Packet,
        [QqAbandon.RegistryId] = body => QqAbandon.TryRead(body).Packet,
        [QrAbandon.RegistryId] = body => QrAbandon.TryRead(body).Packet,
        [PcQuestEmotion.RegistryId] = body => PcQuestEmotion.TryRead(body).Packet,
        [PcQuestFriend.RegistryId] = body => PcQuestFriend.TryRead(body).Packet,
        [PcUpdateExp.RegistryId] = body => PcUpdateExp.TryRead(body).Packet,
        [PcUpdateMoney.RegistryId] = body => PcUpdateMoney.TryRead(body).Packet,
        [PrLobbyEnter.RegistryId] = body => PrLobbyEnter.TryRead(body).Packet,
        [PcLobbyInitRoomList.RegistryId] = body => PcLobbyInitRoomList.TryRead(body).Packet,
        [PcLobbyInitUserList.RegistryId] = body => PcLobbyInitUserList.TryRead(body).Packet,
        [PcChatMsg.RegistryId] = body => PcChatMsg.TryRead(body).Packet,
        [PcChatError.RegistryId] = body => PcChatError.TryRead(body).Packet,
        [PcFriendFirst.RegistryId] = body => PcFriendFirst.TryRead(body).Packet,
        [PcFriendList.RegistryId] = body => PcFriendList.TryRead(body).Packet,
        [PcFriendState.RegistryId] = body => PcFriendState.TryRead(body).Packet,
        [PqAddFriend.RegistryId] = body => PqAddFriend.TryRead(body).Packet,
        [PrAddFriend.RegistryId] = body => PrAddFriend.TryRead(body).Packet,
        [PqAdmitAddFriend.RegistryId] = body => PqAdmitAddFriend.TryRead(body).Packet,
        [PrAdmitAddFriend.RegistryId] = body => PrAdmitAddFriend.TryRead(body).Packet,
        [PqDelFriend.RegistryId] = body => PqDelFriend.TryRead(body).Packet,
        [PrDelFriend.RegistryId] = body => PrDelFriend.TryRead(body).Packet,
        [PqBlockFriend.RegistryId] = body => PqBlockFriend.TryRead(body).Packet,
        [PrBlockFriend.RegistryId] = body => PrBlockFriend.TryRead(body).Packet,
        [PqMyStateChange.RegistryId] = body => PqMyStateChange.TryRead(body).Packet,
        [PrMyStateChange.RegistryId] = body => PrMyStateChange.TryRead(body).Packet,
        [PcGameAgentList.RegistryId] = body => PcGameAgentList.TryRead(body).Packet,
        [PqLoginAgent.RegistryId] = body => PqLoginAgent.TryRead(body).Packet,
        [PrLoginAgent.RegistryId] = body => PrLoginAgent.TryRead(body).Packet,
        [PqUserInfo.RegistryId] = body => PqUserInfo.TryRead(body).Packet,
        [PrUserInfo.RegistryId] = body => PrUserInfo.TryRead(body).Packet,
        [PqSoulMateAddSoulMate.RegistryId] = body => PqSoulMateAddSoulMate.TryRead(body).Packet,
        [PrSoulMateAddSoulMate.RegistryId] = body => PrSoulMateAddSoulMate.TryRead(body).Packet,
        [PcSoulMateRequestedAddSoulMate.RegistryId] = body => PcSoulMateRequestedAddSoulMate.TryRead(body).Packet,
        [PrSoulMateRequestedAddSoulMate.RegistryId] = body => PrSoulMateRequestedAddSoulMate.TryRead(body).Packet,
        [PcSoulMateResultAddSoulMate.RegistryId] = body => PcSoulMateResultAddSoulMate.TryRead(body).Packet,
        [PcSoulMateAddSoulMate.RegistryId] = body => PcSoulMateAddSoulMate.TryRead(body).Packet,
        [PqSoulMateDelSoulMate.RegistryId] = body => PqSoulMateDelSoulMate.TryRead(body).Packet,
        [PcSoulMateDelSoulMate.RegistryId] = body => PcSoulMateDelSoulMate.TryRead(body).Packet,
        [PcSoulMateTellLogInOut.RegistryId] = body => PcSoulMateTellLogInOut.TryRead(body).Packet,
        [PcSoulMateUpdateMateInfo.RegistryId] = body => PcSoulMateUpdateMateInfo.TryRead(body).Packet,
        [PcSoulMateUpdateBonusSetting.RegistryId] = body => PcSoulMateUpdateBonusSetting.TryRead(body).Packet,
        [PcSoulMateUpdateSoulPoint.RegistryId] = body => PcSoulMateUpdateSoulPoint.TryRead(body).Packet,
        [PqMakeGuild.RegistryId] = body => PqMakeGuild.TryRead(body).Packet,
        [PrMakeGuild.RegistryId] = body => PrMakeGuild.TryRead(body).Packet,
        [PqInvitingGuild.RegistryId] = body => PqInvitingGuild.TryRead(body).Packet,
        [PrInvitingGuild.RegistryId] = body => PrInvitingGuild.TryRead(body).Packet,
        [PcInvitingGuild.RegistryId] = body => PcInvitingGuild.TryRead(body).Packet,
        [PaInvitingGuild.RegistryId] = body => PaInvitingGuild.TryRead(body).Packet,
        [PcInvitedGuild.RegistryId] = body => PcInvitedGuild.TryRead(body).Packet,
        [PqQuitGuild.RegistryId] = body => PqQuitGuild.TryRead(body).Packet,
        [PrQuitGuild.RegistryId] = body => PrQuitGuild.TryRead(body).Packet,
        [PqSetGuildMaster.RegistryId] = body => PqSetGuildMaster.TryRead(body).Packet,
        [PrSetGuildMaster.RegistryId] = body => PrSetGuildMaster.TryRead(body).Packet,
        [PqGuildMemberGrade.RegistryId] = body => PqGuildMemberGrade.TryRead(body).Packet,
        [PrGuildMemberGrade.RegistryId] = body => PrGuildMemberGrade.TryRead(body).Packet,
        [PqSetGuildMessage.RegistryId] = body => PqSetGuildMessage.TryRead(body).Packet,
        [PrSetGuildMessage.RegistryId] = body => PrSetGuildMessage.TryRead(body).Packet,
        [PcUpdateGuild.RegistryId] = body => PcUpdateGuild.TryRead(body).Packet,
        [PcUpdateGuildMessage.RegistryId] = body => PcUpdateGuildMessage.TryRead(body).Packet,
        [PcUpdateGuildRank.RegistryId] = body => PcUpdateGuildRank.TryRead(body).Packet,
        [PcNotifyConnect.RegistryId] = body => PcNotifyConnect.TryRead(body).Packet,
        [PcNotifyChange.RegistryId] = body => PcNotifyChange.TryRead(body).Packet,
        [PcAffectGP.RegistryId] = body => PcAffectGP.TryRead(body).Packet,
        [PcFriendLevelUpdate.RegistryId] = body => PcFriendLevelUpdate.TryRead(body).Packet,
        [PqRankingTotal.RegistryId] = body => PqRankingTotal.TryRead(body).Packet,
        [PrRankingTotal.RegistryId] = body => PrRankingTotal.TryRead(body).Packet,
        [PqGetUserRank.RegistryId] = body => PqGetUserRank.TryRead(body).Packet,
        [PrGetUserRank.RegistryId] = body => PrGetUserRank.TryRead(body).Packet,
        [PqGetUserRanking.RegistryId] = body => PqGetUserRanking.TryRead(body).Packet,
        [PrGetUserRanking.RegistryId] = body => PrGetUserRanking.TryRead(body).Packet,
        [PqUserRankingSearch.RegistryId] = body => PqUserRankingSearch.TryRead(body).Packet,
        [PrUserRankingSearch.RegistryId] = body => PrUserRankingSearch.TryRead(body).Packet,
        [PrTeamRankingSearch.RegistryId] = body => PrTeamRankingSearch.TryRead(body).Packet,
        [PqRankUserInfo.RegistryId] = body => PqRankUserInfo.TryRead(body).Packet,
        [PrRankUserInfo.RegistryId] = body => PrRankUserInfo.TryRead(body).Packet,
        [PrLobbyLeave.RegistryId] = body => PrLobbyLeave.TryRead(body).Packet,
        [PqGameSessionCreate.RegistryId] = body => PqGameSessionCreate.TryRead(body).Packet,
        [PqGameSessionEnter.RegistryId] = body => PqGameSessionEnter.TryRead(body).Packet,
        [PqGameSessionQuickJoin.RegistryId] = body => PqGameSessionQuickJoin.TryRead(body).Packet,
        [PcGameSessionInit.RegistryId] = body => PcGameSessionInit.TryRead(body).Packet,
        [PrGameSessionCreateFail.RegistryId] = body => PrGameSessionCreateFail.TryRead(body).Packet,
        [PrGameSessionEnterFail.RegistryId] = body => PrGameSessionEnterFail.TryRead(body).Packet,
        [PrGameSessionQuickJoinFail.RegistryId] = body => PrGameSessionQuickJoinFail.TryRead(body).Packet,
        [PrGameSessionLeave.RegistryId] = body => PrGameSessionLeave.TryRead(body).Packet,
        [PcGameSessionUpdateSlot.RegistryId] = body => PcGameSessionUpdateSlot.TryRead(body).Packet,
        [PcGameSessionUpdateOption.RegistryId] = body => PcGameSessionUpdateOption.TryRead(body).Packet,
        [PcGameSessionReady.RegistryId] = body => PcGameSessionReady.TryRead(body).Packet,
        [PqGameSessionUserExpel.RegistryId] = body => PqGameSessionUserExpel.TryRead(body).Packet,
        [PcGameSessionChangeTeam.RegistryId] = body => PcGameSessionChangeTeam.TryRead(body).Packet,
        [PcGameSessionUpdateRoomGrade.RegistryId] = body => PcGameSessionUpdateRoomGrade.TryRead(body).Packet,
        [PcGameSessionChangeWeapon.RegistryId] = body => PcGameSessionChangeWeapon.TryRead(body).Packet,
        [PcGameSessionChangeGameOption.RegistryId] = body => PcGameSessionChangeGameOption.TryRead(body).Packet,
        [PcGameSessionOpenCloseSlot.RegistryId] = body => PcGameSessionOpenCloseSlot.TryRead(body).Packet,
        [PcGameSessionUserExpel.RegistryId] = body => PcGameSessionUserExpel.TryRead(body).Packet,
        [PqGameSessionChiefDecision.RegistryId] = body => PqGameSessionChiefDecision.TryRead(body).Packet,
        [PcGameSessionChiefDecision.RegistryId] = body => PcGameSessionChiefDecision.TryRead(body).Packet,
        [PqGameSessionChallengeChief.RegistryId] = body => PqGameSessionChallengeChief.TryRead(body).Packet,
        [PcGameSessionChallengeChief.RegistryId] = body => PcGameSessionChallengeChief.TryRead(body).Packet,
        [PqGameSessionCancelChief.RegistryId] = body => PqGameSessionCancelChief.TryRead(body).Packet,
        [PcGameSessionCancelChief.RegistryId] = body => PcGameSessionCancelChief.TryRead(body).Packet,
        [PcGameSessionFailChallengeChief.RegistryId] = body => PcGameSessionFailChallengeChief.TryRead(body).Packet,
        [PcLobbyUpdateRoomList.RegistryId] = body => PcLobbyUpdateRoomList.TryRead(body).Packet,
        [PrLobbyViewRoomSimpleInfo.RegistryId] = body => PrLobbyViewRoomSimpleInfo.TryRead(body).Packet,
        [PqGameSessionStartGame.RegistryId] = body => PqGameSessionStartGame.TryRead(body).Packet,
        [PcGameSessionStartGame.RegistryId] = body => PcGameSessionStartGame.TryRead(body).Packet,
        [PqGameSessionReportEnemies.RegistryId] = body => PqGameSessionReportEnemies.TryRead(body).Packet,
        [PcGamePlayLoadingDone.RegistryId] = body => PcGamePlayLoadingDone.TryRead(body).Packet,
        [PqGameSessionStartMissionLevel.RegistryId] = body => PqGameSessionStartMissionLevel.TryRead(body).Packet,
        [PcGameSessionStartMissionLevel.RegistryId] = body => PcGameSessionStartMissionLevel.TryRead(body).Packet,
        [PqGameSessionMissionLevelReady.RegistryId] = body => PqGameSessionMissionLevelReady.TryRead(body).Packet,
        [PqGameSessionStartMissionEnemyTurn.RegistryId] = body => PqGameSessionStartMissionEnemyTurn.TryRead(body).Packet,
        [PcGameSessionFinishMissionEnemyTurn.RegistryId] = body => PcGameSessionFinishMissionEnemyTurn.TryRead(body).Packet,
        [PcGamePlayTurnStart.RegistryId] = body => PcGamePlayTurnStart.TryRead(body).Packet,
        [PcGamePlayGiveUp.RegistryId] = body => PcGamePlayGiveUp.TryRead(body).Packet,
        [PcGamePlayLeaveUser.RegistryId] = body => PcGamePlayLeaveUser.TryRead(body).Packet,
        [PcGamePlayScenario.RegistryId] = body => PcGamePlayScenario.TryRead(body).Packet,
        [PcGamePlayEndScenario.RegistryId] = body => PcGamePlayEndScenario.TryRead(body).Packet,
        [PcGamePlayTurnEnd.RegistryId] = body => PcGamePlayTurnEnd.TryRead(body).Packet,
        [PcGamePlayPassTurn.RegistryId] = body => PcGamePlayPassTurn.TryRead(body).Packet,
        [PcGamePlayMove.RegistryId] = body => PcGamePlayMove.TryRead(body).Packet,
        [PcGamePlaySetPos.RegistryId] = body => PcGamePlaySetPos.TryRead(body).Packet,
        [PcGamePlayDeathByDrop.RegistryId] = body => PcGamePlayDeathByDrop.TryRead(body).Packet,
        [PqGamePlayMakeGhost.RegistryId] = body => PqGamePlayMakeGhost.TryRead(body).Packet,
        [PcGamePlayMakeGhost.RegistryId] = body => PcGamePlayMakeGhost.TryRead(body).Packet,
        [PcGamePlayUseItem.RegistryId] = body => PcGamePlayUseItem.TryRead(body).Packet,
        [PcGamePlaySpendItem.RegistryId] = body => PcGamePlaySpendItem.TryRead(body).Packet,
        [PcGamePlayForsakeItem.RegistryId] = body => PcGamePlayForsakeItem.TryRead(body).Packet,
        [PcGamePlayForsakeActiveItem.RegistryId] = body => PcGamePlayForsakeActiveItem.TryRead(body).Packet,
        [PcGamePlayEatItemBox.RegistryId] = body => PcGamePlayEatItemBox.TryRead(body).Packet,
        [PcGamePlayEatBonusItem.RegistryId] = body => PcGamePlayEatBonusItem.TryRead(body).Packet,
        [PcGamePlaySetGhostTarget.RegistryId] = body => PcGamePlaySetGhostTarget.TryRead(body).Packet,
        [PcGameSessionEndGame.RegistryId] = body => PcGameSessionEndGame.TryRead(body).Packet,
        [PcResultSetReward.RegistryId] = body => PcResultSetReward.TryRead(body).Packet,
        [PqResultRandSelect.RegistryId] = body => PqResultRandSelect.TryRead(body).Packet,
        [PqResultSelectCard.RegistryId] = body => PqResultSelectCard.TryRead(body).Packet,
        [PrResultSelectCard.RegistryId] = body => PrResultSelectCard.TryRead(body).Packet,
        [PrResultAlreadyOpend.RegistryId] = body => PrResultAlreadyOpend.TryRead(body).Packet,
    };

    private static object Decode(uint registryId, byte[] body) =>
        Decoders.TryGetValue(registryId, out var decode)
            ? decode(body) ?? throw new InvalidOperationException($"{NameOf(registryId)} refused a recorded body")
            : throw new InvalidOperationException(
                $"{NameOf(registryId)} has a declared layout; add it to {nameof(Decoders)} so the layout is checked");

    private static IEnumerable<(string WireName, uint RegistryId, bool IsPacket)> ImplementedClasses() =>
        from type in typeof(ProtocolAssemblyMarker).Assembly.GetExportedTypes()
        let wireClass = type.GetCustomAttribute<WireClassAttribute>(inherit: false)
        where wireClass is not null
        select (wireClass.Name, RegistryIds.Of(wireClass.Name), type.GetMethod("TryRead") is not null);

    private static string NameOf(uint registryId) =>
        WireContract.Spec.Classes.FirstOrDefault(spec => spec.RegistryId == registryId)?.WireName
        ?? registryId.ToString("X8", CultureInfo.InvariantCulture);

    private static byte[] Written(IPacket packet)
    {
        var destination = new ArrayBufferWriter<byte>();
        packet.Write(destination);
        return destination.WrittenSpan.ToArray();
    }

    private static uint LeadingId(byte[] body) =>
        body.Length >= sizeof(uint) ? BinaryPrimitives.ReadUInt32LittleEndian(body) : 0;

    private sealed record Replay(PacketError Error, byte[]? Written)
    {
        public static Replay Of<TPacket>(PacketReadResult<TPacket> result, Func<TPacket, Action<IBufferWriter<byte>>> write)
            where TPacket : class
        {
            if (!result.Succeeded)
            {
                return new Replay(result.Error, null);
            }

            var destination = new ArrayBufferWriter<byte>();
            write(result.Packet)(destination);
            return new Replay(PacketError.None, destination.WrittenSpan.ToArray());
        }
    }
}
