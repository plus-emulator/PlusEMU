namespace Plus.Communication.Packets.Incoming;

public static class ClientPacketHeader
{
    // Handshake
    public const uint InitDiffieHandshakeEvent = 1237;
    public const uint CompleteDiffieHandshakeEvent = 261;
    public const uint UniqueIdEvent = 2069;
    public const uint SSOTicketEvent = 1438;
    public const uint InfoRetrieveEvent = 1298;

    // Avatar
    public const uint CheckUserNameEvent = 3866;
    public const uint ChangeUserNameEvent = 998;
    public const uint GetWardrobeEvent = 3197;
    public const uint SaveWardrobeOutfitEvent = 845;
    public const uint GetUserNftWardrobeEvent = 3570;
    public const uint GetSelectedNftWardrobeOutfitEvent = 930;
    public const uint SaveUserNftWardrobeEvent = 419;

    // Collectibles hub
    public const uint GetCollectibleWalletAddressesEvent = 3817;
    public const uint GetCollectorScoreEvent = 1038;
    public const uint GetNftCollectionsEvent = 1812;
    public const uint ClaimNftCollectionBonusEvent = 1380;
    public const uint ClaimNftCollectionRewardEvent = 2841;
    public const uint GetNftStoreOffersEvent = 3124;
    public const uint PurchaseNftStoreOfferEvent = 276;
    public const uint GetCollectibleMintableItemTypesEvent = 803;
    public const uint GetCollectibleMintingEnabledEvent = 1580;
    public const uint MintCollectibleEvent = 1981;
    public const uint GetNftClaimsEvent = 523;
    public const uint ClaimNftRewardsEvent = 974;

    //Preferences
    public const uint SetChatStylePreferenceEvent = 2054;
    public const uint SetChatDisplayPreferencesEvent = 3231;
    public const uint SetOnlineIndicatorPreferenceEvent = 3054;
    public const uint SetKeyboardLayoutPreferenceEvent = 3482;
    public const uint SetChatPreferenceEvent = 65476;

    // Wired UI furni
    public const uint WiredUiGetConfigurationEvent = 3069;
    public const uint WiredUiUpdateConfigurationEvent = 3092;
    public const uint WiredUiInputEvent = 1916;
    public const uint WiredUiCloseEvent = 2285;

    // Cinematic Wired
    public const uint CompleteCinematicSpeechEvent = 3993;
    public const uint SkipCinematicCameraEvent = 681;

    // Catalog
    public const uint GetCatalogPageEvent = 3742;
    public const uint GetProductOfferEvent = 2050;
    public const uint GetKickbackInfoEvent = 642;
    public const uint GetClubGiftInfoEvent = 3623;
    public const uint PurchaseFromCatalogEvent = 3179;
    public const uint PurchaseFromCatalogAsGiftEvent = 2708;
    public const uint GetBundleDiscountRulesetEvent = 3444;
    public const uint GetNextTargetedOfferEvent = 1032;
    public const uint GetTargetedOfferEvent = 3858;
    public const uint PurchaseTargetedOfferEvent = 1938;
    public const uint SetTargetedOfferStateEvent = 3657;
    public const uint ShopTargetedOfferViewedEvent = 1561;

    // Polls
    public const uint PollStartEvent = 1853;
    public const uint PollRejectEvent = 651;
    public const uint PollAnswerEvent = 3554;

    // Navigator
    public const uint NavigatorAddSavedSearchEvent = 1534;
    public const uint NavigatorDeleteSavedSearchEvent = 19;
    public const uint SetNewNavigatorWindowPreferencesEvent = 2955;
    public const uint NavigatorSetSearchCodeViewModeEvent = 822;
    public const uint NavigatorAddCollapsedCategoryEvent = 246;
    public const uint NavigatorRemoveCollapsedCategoryEvent = 1143;
    public const uint GetCategoriesWithUserCountEvent = 2630;

    // Messenger
    public const uint GetFriendRequestsEvent = 649;

    // Quests
    public const uint GetQuestListEvent = 625;
    public const uint StartQuestEvent = 314;
    public const uint GetCurrentQuestEvent = 2684;
    public const uint RejectQuestEvent = 454;

    // Room Avatar
    public const uint ActionEvent = 2475;
    public const uint ApplySignEvent = 68;
    public const uint DanceEvent = 349;
    public const uint SitEvent = 241;
    public const uint ChangeMottoEvent = 693;
    public const uint LookToEvent = 254;
    public const uint DropHandItemEvent = 2688;

    // Room Connection
    public const uint OpenFlatConnectionEvent = 3363;
    public const uint GoToFlatEvent = 65442;

    // Room Chat
    public const uint ChatEvent = 91;
    public const uint ShoutEvent = 3662;
    public const uint WhisperEvent = 2587;

    // Room Engine

    // Room Settings

    // Room Action

    // Users
    public const uint GetIgnoredUsersEvent = 380;
    public const uint GetCustomFilterEvent = 1169;
    public const uint AddCustomFilterWordEvent = 3346;
    public const uint RemoveCustomFilterWordEvent = 1248;

    // Moderation
    public const uint OpenHelpToolEvent = 1196;
    public const uint CallForHelpPendingCallsDeletedEvent = 981;
    public const uint ModeratorActionEvent = 1828;
    public const uint ModerationCautionEvent = 3198;
    public const uint ModerationMuteEvent = 2689;
    public const uint ModerationTradeLockEvent = 2554;
    public const uint GetModeratorUserRoomVisitsEvent = 1276;
    public const uint ModerationKickEvent = 1008;
    public const uint GetModeratorRoomInfoEvent = 1317;
    public const uint GetModeratorUserInfoEvent = 516;
    public const uint GetModeratorRoomChatlogEvent = 407;
    public const uint ModerateRoomEvent = 3438;
    public const uint GetModeratorUserChatlogEvent = 792;
    public const uint GetModeratorTicketChatlogsEvent = 191;
    public const uint ModerationMsgEvent = 1862;
    public const uint ModerationBanEvent = 1329;
    public const uint SubmitNewTicketEvent = 3523;
    public const uint CloseIssueDefaultActionEvent = 709;
    public const uint CallForHelpFromPhotoEvent = 868;
    public const uint CallForHelpFromSelfieEvent = 3500;
    public const uint CallForHelpFromIMEvent = 2722;
    public const uint GetDefaultSanctionEvent = 2500;
    public const uint DefaultSanctionEvent = 1646;
    public const uint GetMyReportStatusEvent = 2927;
    public const uint AppealReportEvent = 2251;

    // Inventory
    public const uint GetCreditsInfoEvent = 1474;
    public const uint GetAchievementsEvent = 1429;
    public const uint GetBadgesEvent = 1703;
    public const uint GetBadgeLeaderboardEvent = 2563;
    public const uint RequestFurniInventoryEvent = 308;
    public const uint SetActivatedBadgesEvent = 1066;
    public const uint AvatarEffectActivatedEvent = 1042;
    public const uint AvatarEffectSelectedEvent = 3833;

    public const uint InitTradeEvent = 432;
    public const uint TradingCancelConfirmEvent = 161;
    public const uint TradingModifyEvent = 2516;
    public const uint TradingOfferItemEvent = 193;
    public const uint TradingCancelEvent = 1294;
    public const uint TradingConfirmEvent = 3901;
    public const uint TradingOfferItemsEvent = 1228;
    public const uint TradingRemoveItemEvent = 2551;
    public const uint TradingAcceptEvent = 3461;

    // Register
    public const uint UpdateFigureDataEvent = 3748;

    // Groups
    public const uint GetBadgeEditorPartsEvent = 1485;
    public const uint GetGroupCreationWindowEvent = 2792;
    public const uint GetGroupFurniSettingsEvent = 3789;
    public const uint DeclineGroupMembershipEvent = 2297;
    public const uint JoinGroupEvent = 2067;
    public const uint UpdateGroupColoursEvent = 198;
    public const uint SetGroupFavouriteEvent = 422;
    public const uint GetGroupMembersEvent = 2700;
    public const uint GetGroupListEvent = 3873;
    public const uint RespondToGroupInvitationEvent = 2778;
    public const uint RejectAllGroupInvitationsEvent = 1616;
    public const uint CancelGroupInvitationEvent = 2884;
    public const uint GetGroupInvitationSettingsEvent = 2119;
    public const uint SetGroupInvitationSettingsEvent = 1535;
    public const uint InviteUserToGroupEvent = 2815;
    public const uint InviteRoomUserToGroupEvent = 4;

    // Group Forums
    public const uint PostGroupContentEvent = 3125;
    public const uint GetForumStatsEvent = 3683;
    public const uint GetForumThreadEvent = 583;
    public const uint UpdateForumReadMarkersEvent = 3187;
    public const uint GetForumsUnreadCountEvent = 2867;
    public const uint CallForHelpFromForumThreadEvent = 1582;
    public const uint CallForHelpFromForumMessageEvent = 141;

    // Sound


    // Ambassador

    public const uint AmbassadorAlertEvent = 2471;

    public const uint RemoveMyRightsEvent = 1594;
    public const uint GiveHandItemEvent = 1609;
    public const uint PassCarryItemToPetEvent = 1216;
    public const uint GoToHotelViewEvent = 941;
    public const uint GetRoomFilterListEvent = 2693;
    public const uint GetPromoArticlesEvent = 2099;
    public const uint ModifyWhoCanRideHorseEvent = 2510;
    public const uint TogglePetBreedingPermissionEvent = 1083;
    public const uint BreedPetsEvent = 3656;
    public const uint ClassifyRoomUsersEvent = 611;
    public const uint ClassifyPeerUsersEvent = 1114;
    public const uint ConfirmPetBreedingEvent = 839;
    public const uint CancelPetBreedingEvent = 609;
    public const uint HarvestPlantEvent = 180;
    public const uint CompostPlantEvent = 2244;
    public const uint RemoveFriendEvent = 2852;
    public const uint RefreshCampaignEvent = 1079;
    public const uint AcceptFriendEvent = 1467;
    public const uint FollowFriendEvent = 1834;
    public const uint VisitUserEvent = 3641;
    public const uint SaveBotActionEvent = 1465;
    public const uint LetUserInEvent = 2026;
    public const uint GetMarketplaceItemStatsEvent = 711;
    public const uint GetSellablePetPalettesEvent = 1113;
    public const uint OpenCampaignCalendarDoorAsStaffEvent = 3943;
    public const uint SetUIFlagsEvent = 3451;
    public const uint DeleteRoomEvent = 2134;
    public const uint SetSoundSettingsEvent = 1124;
    public const uint GetSoundSettingsEvent = 328;
    public const uint IncomeRewardStatusEvent = 3599;
    public const uint IncomeRewardClaimEvent = 1671;
    public const uint FriendListUpdateEvent = 3007;
    public const uint FriendFurniConfirmLockEvent = 90;
    public const uint UseHabboWheelEvent = 919;
    public const uint SaveRoomSettingsEvent = 1647;
    public const uint ToggleMoodlightEvent = 1583;
    public const uint GetConcurrentUsersGoalProgressEvent = 2105;
    public const uint SetMannequinNameEvent = 457;
    public const uint OneWayGateEvent = 1708;
    public const uint EventTrackerEvent = 65429;
    public const uint GetOccupiedTilesEvent = 3680;
    public const uint PickUpPetEvent = 1687;
    public const uint GetPetInventoryEvent = 3145;
    public const uint GetRoomEntryTileEvent = 3589;
    public const uint GetOwnOffersEvent = 1873;
    public const uint CheckPetNameEvent = 1213;
    public const uint SetUserFocusPreferenceEvent = 1951;
    public const uint SubmitBullyReportEvent = 796;
    public const uint RemoveRightsEvent = 3904;
    public const uint MakeOfferEvent = 3860;
    public const uint KickUserEvent = 873;
    public const uint GetRoomSettingsEvent = 1722;
    public const uint GetThreadsListDataEvent = 912;
    public const uint OpenWiredEvent = 3245;
    public const uint WiredMonitorRequestEvent = 10021;
    public const uint WiredRoomLogsPageEvent = 835;
    public const uint WiredRoomSettingsRequestEvent = 10022;
    public const uint WiredRoomSettingsSaveEvent = 10023;
    public const uint WiredGetRoomSettingsEvent = 537;
    public const uint WiredSetRoomSettingsEvent = 3390;
    public const uint WiredSetPreferencesEvent = 1142;
    public const uint WiredMenuPermissionsSaveEvent = 65465;
    public const uint WiredRoomUpdateEvent = 2953;
    public const uint ClickFurniEvent = 3313;
    public const uint ClickCharacterEvent = 3912;
    public const uint WiredClickUserEvent = 3952;
    public const uint WiredUserVariablesRequestEvent = 10024;
    public const uint WiredUserVariableUpdateEvent = 10025;
    public const uint WiredUserVariableManageEvent = 10026;
    public const uint WiredVariableHoldersPageEvent = 65307;
    public const uint WiredVariableHoldersRequestEvent = 65441;
    public const uint WiredVariableHashesEvent = 2633;
    public const uint WiredAllVariablesRequestEvent = 1002;
    public const uint SaveWiredEffectConfigEvent = 3;
    public const uint ApplySnapshotEvent = 76;
    public const uint SaveWiredSelectorConfigEvent = 1403;
    public const uint SaveWiredAddonConfigEvent = 327;
    public const uint SaveWiredVariableConfigEvent = 1502;
    public const uint GetRoomEntryDataEvent = 65460;
    public const uint JoinQueueEvent = 65471;
    public const uint CanCreateRoomEvent = 1821;
    public const uint SetTonerEvent = 1964;
    public const uint RecolorFurnitureEvent = 2402;
    public const uint SaveWiredTriggerConfigEvent = 3700;
    public const uint PlaceBotEvent = 3625;
    public const uint MoveEntityInFlatEvent = 2152;
    public const uint GetRelationshipsEvent = 3857;
    public const uint SetMessengerInviteStatusEvent = 3116;
    public const uint UseFurnitureEvent = 3922;
    public const uint SetRandomStateEvent = 3370;
    public const uint GetUserFlatCatsEvent = 3674;
    public const uint AssignRightsEvent = 1416;
    public const uint GetRoomBannedUsersEvent = 2946;
    public const uint ReleaseTicketEvent = 2861;
    public const uint OpenPlayerProfileEvent = 2482;
    public const uint GetSanctionStatusEvent = 3090;
    public const uint CreditFurniRedeemEvent = 2422;
    public const uint DisconnectEvent = 2100;
    public const uint PickupObjectEvent = 3222;
    public const uint FindRandomFriendingRoomEvent = 3579;
    public const uint UseSellableClothingEvent = 1870;
    public const uint MoveObjectEvent = 1988;
    public const uint GetFurnitureAliasesEvent = 1565;
    public const uint TakeAdminRightsEvent = 2149;
    public const uint ModifyRoomFilterListEvent = 3575;
    public const uint MoodlightUpdateEvent = 936;
    public const uint GetPetTrainingPanelEvent = 3099;
    public const uint GetSongInfoEvent = 495;
    public const uint UseWallItemEvent = 1840;
    public const uint GetTalentTrackEvent = 1055;
    public const uint GiveAdminRightsEvent = 766;
    public const uint GetCatalogIndexEvent = 540;
    public const uint BuildersClubPlaceRoomItemEvent = 1442;
    public const uint BuildersClubPlaceWallItemEvent = 1911;
    public const uint GetGuideReportingStatusEvent = 3631;
    public const uint CancelOfferEvent = 3144;
    public const uint CancelAllOffersEvent = 291;
    public const uint ReplenishRespectEvent = 668;
    public const uint GetHotLooksEvent = 1011;
    public const uint GetBadgeInfoEvent = 1043;
    public const uint RequestBadgeEvent = 105;
    public const uint GetBadgeRequestStatusEvent = 1784;
    public const uint AcceptAllGroupMembershipsEvent = 3768;
    public const uint UnblockGroupMemberEvent = 3433;
    // The number of the HTML5 client; the AIR client has no message for it.
    public const uint RelinkTeleportersEvent = 2291;
    public const uint SaveWiredConditionConfigEvent = 2507;
    public const uint RedeemVoucherEvent = 588;
    public const uint ThrowDiceEvent = 3038;
    public const uint CraftSecretEvent = 2545;
    public const uint SetRelationshipEvent = 3111;
    public const uint RequestFriendEvent = 2188;
    public const uint MemoryPerformanceEvent = 1512;
    public const uint ToggleYouTubeVideoEvent = 2644;
    public const uint SetMannequinFigureEvent = 3121;
    public const uint SetClothingChangeDataEvent = 389;
    public const uint GetEventCategoriesEvent = 2280;
    public const uint DeleteGroupThreadEvent = 2363;
    public const uint PurchaseGroupEvent = 2155;
    public const uint MessengerInitEvent = 329;
    public const uint CancelTypingEvent = 2006;
    public const uint GetMoodlightConfigEvent = 1003;
    public const uint GetGroupInfoEvent = 1034;
    public const uint CreateFlatEvent = 239;
    public const uint LatencyPingRequestEvent = 963;
    public const uint GetSelectedBadgesEvent = 1088;
    public const uint AddStickyNoteEvent = 748;
    public const uint AddPoleNoteEvent = 1745;
    public const uint OpenMysteryTrophyEvent = 1293;
    public const uint RideHorseEvent = 2138;
    public const uint InitializeNewNavigatorEvent = 103;
    public const uint GetForumsListDataEvent = 3549;
    public const uint ToggleMuteToolEvent = 1577;
    public const uint UpdateGroupIdentityEvent = 1405;
    public const uint UpdateStickyNoteEvent = 3837;
    public const uint UnbanUserFromRoomEvent = 3682;
    public const uint UnignoreUserEvent = 207;
    public const uint OpenGiftEvent = 3953;
    public const uint ApplyDecorationEvent = 3600;
    public const uint ScrGetUserInfoEvent = 928;
    public const uint RemoveGroupMemberEvent = 2780;
    public const uint ConfirmRemoveGroupMemberEvent = 3686;
    public const uint DiceOffEvent = 3587;
    public const uint YouTubeGetNextVideo = 2930;
    public const uint RemoveFavouriteRoomEvent = 3350;
    public const uint RespectUserEvent = 2743;
    public const uint AddFavouriteRoomEvent = 1247;
    public const uint DeclineFriendEvent = 3667;
    public const uint StartTypingEvent = 2712;
    public const uint GetGroupFurniConfigEvent = 3127;
    public const uint SendRoomInviteEvent = 1850;
    public const uint RemoveAllRightsEvent = 2028;
    public const uint GetYouTubeTelevisionEvent = 1586;
    public const uint FindNewFriendsEvent = 2739;
    public const uint GetPromotableRoomsEvent = 210;
    public const uint GetBotInventoryEvent = 1160;
    public const uint GetRentableSpaceEvent = 1194;
    public const uint OpenBotActionEvent = 1871;
    public const uint OpenCampaignCalendarDoorEvent = 2705;
    public const uint DeleteGroupPostEvent = 2436;
    public const uint UpdateGroupBadgeEvent = 375;
    public const uint PlaceObjectEvent = 1301;
    public const uint RemoveGroupFavouriteEvent = 1117;
    public const uint UpdateNavigatorSettingsEvent = 2920;
    public const uint CheckGnomeNameEvent = 1920;
    public const uint NavigatorSearchEvent = 361;
    public const uint ToggleStaffPickEvent = 561;
    public const uint GetPetInformationEvent = 3312;
    public const uint GetGuestRoomEvent = 1431;
    public const uint UpdateThreadEvent = 145;
    public const uint AcceptGroupMembershipEvent = 2429;
    public const uint GetMarketplaceConfigurationEvent = 3193;
    public const uint Game2GetWeeklyLeaderboardEvent = 2763;
    public const uint BuyOfferEvent = 1890;
    public const uint RemoveSaddleFromHorseEvent = 1374;
    public const uint GiveRoomScoreEvent = 815;
    public const uint GetHabboClubWindowEvent = 3053;
    public const uint DeleteStickyNoteEvent = 2288;
    public const uint MuteUserEvent = 3043;
    public const uint ApplyHorseEffectEvent = 633;
    public const uint ClientHelloEvent = 4000; //4000
    public const uint HabboSearchEvent = 1907;
    public const uint PickTicketEvent = 1928;
    public const uint GetGiftWrappingConfigurationEvent = 3711;
    public const uint GetCraftingRecipesAvailableEvent = 2157;
    public const uint GetThreadDataEvent = 2934;
    public const uint ManageGroupEvent = 2036;
    public const uint PlacePetEvent = 1054;
    public const uint MovePetEvent = 2844;
    public const uint EditRoomPromotionEvent = 1542;
    public const uint UpdateFloorPropertiesEvent = 758;
    public const uint MoveWallItemEvent = 1956;
    public const uint VersionCheckEvent = 2295;
    public const uint PongEvent = 1726;
    public const uint DeleteGroupEvent = 1494;
    public const uint UpdateGroupSettingsEvent = 1954;
    public const uint GetRecyclerPrizesEvent = 3339;
    public const uint PurchaseRoomAdEvent = 2264;
    public const uint PickUpBotEvent = 486;
    public const uint GetOffersEvent = 543;
    public const uint GetHabboGroupBadgesEvent = 2578;
    public const uint GetUserTagsEvent = 65382;
    public const uint GetGameAchievementsEvent = 65475;
    public const uint GetBonusRareInfoEvent = 478;
    public const uint MoveAvatarEvent = 1106;
    public const uint WalkPreviewEvent = 6298;
    // Carries every named message from a client part to its server plugin (client_extensions range).
    public const uint PluginMessageEvent = 4090;
    public const uint SaveBrandingItemEvent = 836;
    public const uint SetAreaHideEvent = 1868;
    public const uint SaveEnforcedCategorySettingsEvent = 470;
    public const uint RespectPetEvent = 2081;
    public const uint GetMarketplaceCanMakeOfferEvent = 3227;
    public const uint UpdateMagicTileAdjacentEvent = 3218;
    public const uint UpdateMagicTileEvent = 2673;
    public const uint GetStickyNoteEvent = 2553;
    public const uint IgnoreUserEvent = 1505;
    public const uint BlockListInitEvent = 1811;
    public const uint BlockUserEvent = 3110;
    public const uint UnblockUserEvent = 436;
    public const uint BanUserEvent = 22;
    public const uint UpdateForumSettingsEvent = 1883;
    public const uint GetRoomRightsEvent = 2682;
    public const uint SendMsgEvent = 430;
    public const uint GetMessengerHistoryEvent = 3333;
    public const uint CloseTicketEvent = 3497;

    //NotImplemented

    //Camera
    //public const uint InitCameraEvent =;
    //public const uint PhotoCompetitionEvent =;
    //public const uint PublishPhotoEvent =;
    //public const uint PurchasePhotoEvent =;
    //public const uint RenderRoomEvent =;
    //public const uint RenderRoomThumbnailEvent =;

    //campaign
    //public const uint OpenCampaignCalendarDoorAsStaffEvent =;
    //public const uint OpenCampaignCalendarDoorEvent =;

    //catalog
    public const uint GetHabboClubExtendOfferEvent = 351;
    public const uint PurchaseBasicMembershipExtensionEvent = 3717;
    public const uint PurchaseVipMembershipExtensionEvent = 1108;
    public const uint SelectClubGiftEvent = 2768;


    //recycler
    public const uint GetRecyclerStatusEvent = 3998;
    public const uint RecyclerRecycleEvent = 2923;


    //FriendList
    //public const uint FriendFurniConfirmLockEvent =;

    //crafting
    public const uint CraftEvent = 1990;
    //public const uint CraftSecretEvent =;
    public const uint GetCraftableProductsEvent = 1912;
    public const uint GetCraftingRecipeEvent = 3638;
    //public const uint GetCraftingRecipesAvailableEvent =;

    // SnowStorm (AIR Game2).
    public const uint Game2CheckGameDirectoryStatusEvent = 1866;
    public const uint Game2GetAccountGameStatusEvent = 3271;
    public const uint Game2QuickJoinEvent = 2794;
    public const uint Game2LeaveLobbyEvent = 2339;
    public const uint Game2LoadStageReadyEvent = 403;
    public const uint Game2ExitGameEvent = 2750;
    public const uint Game2GameChatEvent = 2917;
    public const uint Game2PlayAgainEvent = 259;
    public const uint Game2SetUserMoveTargetEvent = 1483;
    public const uint Game2ThrowSnowballAtPositionEvent = 3076;
    public const uint Game2ThrowSnowballAtHumanEvent = 208;
    public const uint Game2MakeSnowballEvent = 2217;
    public const uint Game2RequestFullStatusUpdateEvent = 3533;
    public const uint Game2GetTotalLeaderboardEvent = 3985;
    public const uint Game2GetFriendsLeaderboardEvent = 2961;
    public const uint Game2GetWeeklyFriendsLeaderboardEvent = 2204;
    public const uint Game2GetTotalGroupLeaderboardEvent = 1766;
    public const uint Game2GetWeeklyGroupLeaderboardEvent = 2903;
    public const uint GetSnowWarGameTokensOfferEvent = 2809;
    public const uint PurchaseSnowWarGameTokensOfferEvent = 1020;




    public const uint TriggerHabbiconEvent = 852;
    public const uint GetHabbiconShopDataEvent = 2564;
    public const uint GetHabbiconInfoEvent = 3374;
    public const uint BuyHabbiconEvent = 1709;
    public const uint BuyHabbiconCollectionEvent = 3613;
    public const uint ClaimHabbiconEvent = 898;
    public const uint FavoriteHabbiconEvent = 3389;
    public const uint UnfavoriteHabbiconEvent = 2746;
    public const uint UnseenResetCategoryEvent = 3310;
    public const uint UnseenResetItemsEvent = 3706;
    public const uint SendHabbiconEvent = 3761;
    // Camera internal IDs; wire IDs are revision-specific.
    public const uint InitCameraEvent = 2314;
    public const uint PhotoCompetitionEvent = 809;
    public const uint PublishPhotoEvent = 745;
    public const uint PurchasePhotoEvent = 1303;
    public const uint RenderRoomEvent = 2419;
    public const uint RenderRoomThumbnailEvent = 763;
    public const uint GetRewardTracksEvent = 9450;
    public const uint ClaimRewardTrackPrizeEvent = 1310;
    public const uint PurchaseRewardTrackPremiumEvent = 1785;
    // Daily tasks.
    public const uint GetDailyTasksEvent = 4100;
    public const uint ClaimDailyTaskEvent = 4101;
    public const uint GetQuizQuestionsEvent = 3338;
    public const uint PostQuizAnswersEvent = 999;
    // Room music
    public const uint AddJukeboxDiskEvent = 451;
    public const uint RemoveJukeboxDiskEvent = 1688;
    public const uint GetJukeboxPlaylistEvent = 3948;
    public const uint GetSoundMachinePlaylistEvent = 3995;
    public const uint GetUserSongDisksEvent = 3267;
    public const uint GetNowPlayingEvent = 2384;
    public const uint GetOfficialSongIdEvent = 3566;
    public const uint WiredVariableInspectionRequestEvent = 10112;
    public const uint WiredUserVariableUpdate64Event = 10110;
    public const uint WiredUserVariableManage64Event = 10111;
    public const uint WiredUserVariablesRequest64Event = 10113;
    public const uint WiredVariableHoldersRequest64Event = 10114;
    public const uint WiredVariableHoldersPage64Event = 10115;
    // Wired chests and wired trades; see reviews/chest-protocol-map.md.
    public const uint ChestOpenEvent = 2502;
    public const uint ChestCloseEvent = 1235;
    public const uint ChestStartDepositEvent = 2409;
    public const uint ChestWithdrawAllEvent = 2744;
    public const uint ChestWithdrawFurniEvent = 28;
    public const uint ChestWithdrawCoinsEvent = 511;
    public const uint ChestSaveOptionsEvent = 3296;
    public const uint ChestSavePreferencesEvent = 3431;
    public const uint ChestSaveNotificationsEvent = 3939;
    public const uint WiredChestOfferItemsEvent = 2581;
    public const uint WiredChestAcceptEvent = 2421;
    public const uint WiredChestCancelEvent = 2726;
    public const uint ChestUpgradeEvent = 2116;
    public const uint WiredChestLockEvent = 3008;
    public const uint WiredTransactionGetRoomLogsEvent = 3716;
    public const uint WiredTransactionGetChestLogsEvent = 2236;

    // October wired boxes.
    public const uint WiredWebApiKeyRequestEvent = 2179;
    public const uint WiredVariableShareSynchronizeEvent = 209;
    public const uint WiredVariableLeaderboardSubscribeEvent = 1978;
    public const uint SaveWiredLabelTextEvent = 1463;
    public const uint SaveWiredLabelSettingsEvent = 131;
    public const uint WiredLinkRequestConfigEvent = 1965;
    public const uint WiredLinkSaveSelectionEvent = 3982;
    public const uint WiredLinkCreateNetworkEvent = 2278;
    public const uint WiredLinkRenameNetworkEvent = 2854;
    public const uint WiredLinkDeleteNetworkEvent = 1223;
    public const uint WiredLinkGetConnectionsEvent = 3329;
    public const uint GetWiredContractContentsEvent = 1355;
    public const uint UpdateWiredContractEvent = 933;
    public const uint WiredContextMenuClickEvent = 3843;
    // Wired tools sandbox donation.
    public const uint SelfDonateItemEvent = 1377;
    // Wired monitor. The monitor tab sends both requests together.
    public const uint GetWiredRoomStatsEvent = 2989;
    public const uint GetWiredErrorLogsEvent = 1909;
    public const uint ClearWiredErrorLogsEvent = 3688;
    // The inspection tab's value edit, create and delete.
    public const uint WiredSetObjectVariableValueEvent = 3393;
    // The inspection tab's read of one object's variables.
    public const uint WiredGetVariablesForObjectEvent = 2160;
    // The Variables tab's Highlight, Delete and Manage buttons.
    public const uint WiredGetAllVariableHoldersEvent = 1670;
    public const uint WiredDeleteAllVariableHoldersEvent = 1940;
    public const uint WiredGetVariableOwnersPageEvent = 2637;
    public const uint WiredGetUserPermanentVariablesEvent = 530;
    public const uint WiredSetUserPermanentVariableEvent = 1368;

    // Free product claims (cursed dragon adoption) and the new-feature promo expiry.
    public const uint HasClaimedProductEvent = 3178;
    public const uint ClaimProductEvent = 211;
    public const uint GetSecondsUntilEvent = 2186;

    public const uint SelectInitialRoomEvent = 3800;
    public const uint NewUserExperienceGetGiftsEvent = 943;
    public const uint NewUserExperienceScriptProceedEvent = 412;
    public const uint SetPhoneNumberVerificationStatusEvent = 2208;

    public const uint MysteryBoxWaitingCanceledEvent = 3806;

    public const uint RentableSpaceRentEvent = 1701;
    public const uint RentableSpaceCancelRentEvent = 783;
    public const uint GetRentOrBuyoutOfferEvent = 1807;
    public const uint ExtendRentOrBuyoutFurniEvent = 1636;
    public const uint ExtendRentOrBuyoutStripItemEvent = 2444;
    public const uint GetLimitedOfferAppearingNextEvent = 1274;

    public const uint GetTalentTrackLevelEvent = 2238;

    public const uint GuideSessionOnDutyUpdateEvent = 3547;
    public const uint GuideSessionCreateEvent = 3624;
    public const uint GuideSessionGuideDecidesEvent = 165;
    public const uint GuideSessionRequesterCancelsEvent = 2110;
    public const uint GuideSessionMessageEvent = 677;
    public const uint GuideSessionIsTypingEvent = 1888;
    public const uint GuideSessionGetRequesterRoomEvent = 1084;
    public const uint GuideSessionInviteRequesterEvent = 3960;
    public const uint GuideSessionResolvedEvent = 3595;
    public const uint GuideSessionReportEvent = 1350;
    public const uint GuideSessionFeedbackEvent = 3906;

    public const uint ChatReviewGuideDecidesOnOfferEvent = 1280;
    public const uint ChatReviewGuideVoteEvent = 3747;
    public const uint ChatReviewGuideDetachedEvent = 2687;

    public const uint ChangeQueueEvent = 2789;
    public const uint GetRaidProtectionSettingsEvent = 2491;
    public const uint SaveRaidProtectionSettingsEvent = 1629;

    // Community goals and room competitions.
    public const uint GetCommunityGoalProgressEvent = 3355;
    public const uint GetCommunityGoalHallOfFameEvent = 1749;
    public const uint CommunityGoalVoteEvent = 377;
    public const uint GetConcurrentUsersRewardEvent = 178;
    public const uint RoomCompetitionInitEvent = 3202;
    public const uint SubmitRoomToCompetitionEvent = 3784;
    public const uint VoteForRoomEvent = 3701;
    public const uint CompetitionRoomsSearchEvent = 3731;
    public const uint ForwardToACompetitionRoomEvent = 1461;
    public const uint ForwardToASubmittableRoomEvent = 52;
    public const uint ForwardToRandomCompetitionRoomEvent = 3839;
    public const uint GetIsUserPartOfCompetitionEvent = 637;

    // Daily and seasonal quests.
    public const uint GetDailyQuestEvent = 1141;
    public const uint ActivateQuestEvent = 1182;
    public const uint CancelQuestEvent = 811;
    public const uint StartCampaignEvent = 3413;
    public const uint GetSeasonalQuestsOnlyEvent = 3488;
    public const uint GetSeasonalCalendarDailyOfferEvent = 3581;

    // Achievement challenges in furni and treasure hunts.
    public const uint GetResolutionAchievementsEvent = 3430;
    public const uint ResetResolutionAchievementEvent = 1631;
    public const uint ProgressTreasureHuntEvent = 2886;
}
