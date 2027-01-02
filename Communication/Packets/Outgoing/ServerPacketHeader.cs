namespace Plus.Communication.Packets.Outgoing;

public static class ServerPacketHeader
{
    // Handshake
    public const uint SimplePollStartComposer = 3261;
    public const uint SimplePollAnswerComposer = 2210;
    public const uint SimplePollAnswersComposer = 2895;
    public const uint InitDiffieHandshakeComposer = 417;
    public const uint SecretKeyComposer = 2184;
    public const uint AuthenticationOkComposer = 3479;
    public const uint UserObjectComposer = 2319;
    public const uint UserPerksComposer = 1610;
    public const uint KickbackInfoComposer = 3178;
    public const uint UserRightsComposer = 2102;
    public const uint GamePlayerValueComposer = 922;
    public const uint GenericErrorComposer = 680;
    public const uint ErrorReportComposer = 34;
    public const uint RateLimitedComposer = 75;
    public const uint DisconnectReasonComposer = 4000;
    public const uint SetUniqueIdComposer = 3642;
    public const uint AvailabilityStatusComposer = 3331;

    // Avatar
    public const uint WardrobeComposer = 105;
    public const uint UserNftWardrobeComposer = 3409;
    public const uint SelectedNftWardrobeOutfitComposer = 1927;

    // Collectibles hub
    public const uint CollectibleWalletAddressesComposer = 571;
    public const uint CollectorScoreComposer = 436;
    public const uint NftCollectionsComposer = 3175;
    public const uint NftCollectionBonusClaimResultComposer = 3624;
    public const uint NftCollectionRewardClaimResultComposer = 3656;
    public const uint NftStoreOffersComposer = 1632;
    public const uint NftStorePurchaseResultComposer = 1997;
    public const uint CollectibleMintableItemTypesComposer = 3633;
    public const uint CollectibleMintingEnabledComposer = 3848;
    public const uint MintCollectibleResultComposer = 2902;
    public const uint NftClaimsComposer = 3121;
    public const uint NftClaimResultComposer = 1002;
    public const uint EmeraldBalanceComposer = 3634;

    // Catalog
    public const uint CatalogIndexComposer = 1880;
    public const uint CatalogItemDiscountComposer = 2573;
    public const uint BuildersClubSubscriptionStatusComposer = 3896;
    public const uint BuildersClubFurniCountComposer = 3665;
    public const uint BuildersClubPlacementWarningComposer = 423;
    public const uint PurchaseOKComposer = 1513;
    public const uint CatalogOfferComposer = 3224;
    public const uint CatalogPageComposer = 3377;
    public const uint CatalogUpdatedComposer = 2574;
    public const uint HabboClubOffersComposer = 2876;
    public const uint SellablePetBreedsComposer = 2154;
    public const uint GroupFurniConfigComposer = 1549;
    public const uint PresentDeliverErrorComposer = 2824;
    public const uint TargetedOfferComposer = 1087;
    public const uint TargetedOfferNotFoundComposer = 2394;

    // Quests
    public const uint QuestListComposer = 1571;
    public const uint QuestCompletedComposer = 4;
    public const uint QuestAbortedComposer = 1896;
    public const uint QuestStartedComposer = 3916;

    // Room Avatar
    public const uint ActionComposer = 970;
    public const uint SleepComposer = 3060;
    public const uint DanceComposer = 3415;
    public const uint CarryObjectComposer = 78;
    public const uint HandItemReceivedComposer = 3823;
    public const uint AvatarEffectComposer = 2113;
    public const uint OneWayDoorStatusComposer = 1945;

    // Room Chat
    public const uint UserPurchasableChatStylesComposer = 2271;
    public const uint UserPurchasableChatStyleChangedComposer = 3142;
    public const uint ChatComposer = 2261;
    public const uint ShoutComposer = 1263;
    public const uint WhisperComposer = 1295;
    public const uint FloodControlComposer = 3193;
    public const uint UserTypingComposer = 3539;

    // Room Engine
    public const uint UsersComposer = 2379;
    public const uint FurnitureAliasesComposer = 3275;
    public const uint ObjectAddComposer = 19;
    public const uint ObjectsComposer = 3852;
    public const uint ObjectUpdateComposer = 2981;
    public const uint ObjectDataUpdateComposer = 1363;
    public const uint ObjectsDataUpdateComposer = 63;
    public const uint FurniRecolorUpdateComposer = 1059;
    public const uint ObjectRemoveComposer = 1374;
    public const uint ObjectRemoveMultipleComposer = 3804;
    public const uint ItemRemoveMultipleComposer = 261;
    public const uint SlideObjectBundleComposer = 289;
    public const uint ItemsComposer = 2354;
    public const uint ItemAddComposer = 100;
    public const uint ItemUpdateComposer = 2552;
    // Plus-only id, not an official one: furni metadata for the entries above. 5120 is free in the client's and Volt-Renderer's
    // incoming tables.
    public const uint FurnitureMetadataComposer = 5120;
    public const uint WalkPreviewComposer = 5121;
    // Carries every named message between a server plugin and its client part (client_extensions range).
    public const uint PluginMessageComposer = 4090;
    public const uint ItemRemoveComposer = 1190;

    // Room Session
    public const uint RoomForwardComposer = 3715;
    public const uint RoomReadyComposer = 366;
    public const uint OpenConnectionComposer = 1675;
    public const uint CloseConnectionComposer = 3256;
    public const uint FlatAccessibleComposer = 3247;
    public const uint CantConnectComposer = 3697;

    // Room Permissions
    public const uint YouAreControllerComposer = 142;
    public const uint YouAreNotControllerComposer = 1279;
    public const uint YouAreOwnerComposer = 1333;

    // Room Settings
    public const uint RoomSettingsDataComposer = 139;
    public const uint RoomSettingsSavedComposer = 2699;
    public const uint RoomChatSettingsComposer = 74;
    public const uint RoomSettingsSaveErrorComposer = 2153;
    public const uint FlatControllerRemovedComposer = 462;
    public const uint FlatControllerAddedComposer = 748;
    public const uint RoomRightsListComposer = 3979;

    // Room Furniture
    public const uint WiredValidationErrorComposer = 615;
    public const uint WiredMonitorDataComposer = 5101;
    public const uint WiredRoomLogPageComposer = 1987;
    public const uint WiredRoomSettingsDataComposer = 5102;
    public const uint WiredRoomSettingsComposer = 3940;
    public const uint WiredRewardResultComposer = 503;
    public const uint WiredMovementsComposer = 2401;
    public const uint WiredClickSettingsComposer = 2495;
    public const uint WiredClickUserResponseComposer = 3102;
    public const uint InClientLinkComposer = 2414;
    public const uint WiredVariableFxConfigsComposer = 3007;
    public const uint WiredVariableFxConfigsRemovedComposer = 1178;
    public const uint WiredVariableFxStatusComposer = 3951;
    public const uint WiredVariableFxStatusRemovedComposer = 1703;
    public const uint WiredUserVariablesDataComposer = 5103;
    public const uint WiredAllVariablesHashComposer = 940;
    public const uint WiredAllVariablesDiffComposer = 1020;
    public const uint WiredVariableHoldersPageComposer = 9461;
    public const uint WiredVariableHoldersComposer = 9462;
    public const uint HideWiredConfigComposer = 3200;
    public const uint WiredEffectConfigComposer = 2444;
    public const uint WiredSelectorConfigComposer = 59;
    public const uint WiredAddonConfigComposer = 1300;
    public const uint WiredVariableConfigComposer = 268;
    public const uint WiredConditionConfigComposer = 1584;
    public const uint WiredTriggeRconfigComposer = 321;
    public const uint MoodlightConfigComposer = 1949;
    public const uint GroupFurniSettingsComposer = 2281;
    public const uint OpenGiftComposer = 106;

    // Navigator
    public const uint UpdateFavouriteRoomComposer = 2302;
    public const uint NavigatorLiftedRoomsComposer = 3639;
    public const uint NavigatorPreferencesComposer = 1412;
    public const uint NavigatorFlatCatsComposer = 2569;
    public const uint NavigatorMetaDataParserComposer = 1658;
    public const uint NavigatorCollapsedCategoriesComposer = 2253;
    public const uint NavigatorSavedSearchesComposer = 2575;
    public const uint CategoriesWithVisitorCountComposer = 2917;

    // Messenger
    public const uint BuddyListComposer = 377;
    public const uint FriendRequestsComposer = 1853;
    public const uint NewBuddyRequestComposer = 1556;

    // Moderation
    public const uint ModeratorInitComposer = 1066;
    public const uint ModeratorUserRoomVisitsComposer = 634;
    public const uint ModeratorRoomChatlogComposer = 912;
    public const uint ModeratorUserInfoComposer = 918;
    public const uint ModeratorSupportTicketResponseComposer = 1797;
    public const uint ModeratorUserChatlogComposer = 2980;
    public const uint ModeratorRoomInfoComposer = 1643;
    public const uint ModeratorSupportTicketComposer = 2883;
    public const uint ModeratorTicketChatlogComposer = 2729;
    public const uint CallForHelpPendingCallsComposer = 3055;
    public const uint CfhTopicsInitComposer = 3176;

    // Inventory
    public const uint CreditBalanceComposer = 3110;
    public const uint BadgesComposer = 2465;
    public const uint BadgeLeaderboardComposer = 3153;
    public const uint FurniListAddComposer = 2957;
    public const uint FurniListNotificationComposer = 2288;
    public const uint FurniListRemoveComposer = 1825;
    public const uint FurniListRemoveMultipleComposer = 2856;
    public const uint FurniListComposer = 1748;
    public const uint FurniListUpdateComposer = 57;
    public const uint AvatarEffectsComposer = 522;
    public const uint AvatarEffectActivatedComposer = 2835;
    public const uint AvatarEffectExpiredComposer = 2145;
    public const uint AvatarEffectAddedComposer = 3210;
    public const uint TradingErrorComposer = 1434;
    public const uint TradingAcceptComposer = 2503;
    public const uint TradingStartComposer = 2191;
    public const uint TradingUpdateComposer = 1223;
    public const uint TradingClosedComposer = 24;
    public const uint TradingCompleteComposer = 2280;
    public const uint TradingFinishComposer = 3601;

    // Inventory Achievements
    public const uint AchievementsComposer = 437;
    public const uint AchievementScoreComposer = 1931;
    public const uint AchievementUnlockedComposer = 2888;
    public const uint AchievementProgressedComposer = 3537;

    // Notifications
    public const uint ActivityPointsComposer = 2782;
    public const uint HabboActivityPointNotificationComposer = 119;

    // Users
    public const uint ScrSendUserInfoComposer = 3305;
    public const uint IgnoredUsersComposer = 883;

    // Groups
    public const uint UnknownGroupComposer = 3071;
    public const uint GroupMembershipRequestedComposer = 2317;
    public const uint ManageGroupComposer = 15;
    public const uint HabboGroupBadgesComposer = 1982;
    public const uint NewGroupInfoComposer = 869;
    public const uint GroupInfoComposer = 3763;
    public const uint GroupCreationWindowComposer = 2767;
    public const uint GroupMembersComposer = 3872;
    public const uint UpdateFavouriteGroupComposer = 124;
    public const uint GroupMemberUpdatedComposer = 3616;
    public const uint GuildMemberFurniCountInHQComposer = 1779;
    public const uint GroupDeactivatedComposer = 1806;
    public const uint GroupDetailsChangedComposer = 2593;
    public const uint RefreshFavouriteGroupComposer = 129;
    public const uint HabboGroupJoinFailedComposer = 1487;
    public const uint GuildEditFailedComposer = 18;
    public const uint GuildMemberMgmtFailedComposer = 179;
    public const uint GroupListResultComposer = 2366;
    public const uint GroupInvitationActionResultComposer = 3181;
    public const uint GroupInvitationCountComposer = 3185;
    public const uint GroupInvitationChangedComposer = 49;
    public const uint GroupInvitationSettingsComposer = 3447;
    public const uint GroupInvitationSentComposer = 2661;

    // Group Forums
    public const uint ForumsListDataComposer = 3011;
    public const uint ForumDataComposer = 734;
    public const uint ThreadCreatedComposer = 3977;
    public const uint ThreadDataComposer = 1711;
    public const uint ThreadsListDataComposer = 2295;
    public const uint ThreadUpdatedComposer = 2626;
    public const uint ThreadReplyComposer = 10;
    public const uint ForumsUnreadCountComposer = 1605;

    // Sound
    public const uint SoundSettingsComposer = 981;

    public const uint AvatarAspectUpdateComposer = 2789;
    public const uint RoomErrorNotifComposer = 3787;
    public const uint FollowFriendFailedComposer = 2454;

    public const uint FindFriendsProcessResultComposer = 2992;
    public const uint UserChangeComposer = 3456;
    public const uint FloorHeightMapComposer = 3934;
    public const uint RoomInfoUpdatedComposer = 247;
    public const uint MessengerErrorComposer = 640;
    public const uint MarketplaceCanMakeOfferResultComposer = 1483;
    public const uint GameAccountStatusComposer = 2553;
    public const uint UpdateUsernameComposer = 1747;
    public const uint VoucherRedeemOkComposer = 2083;
    public const uint FigureSetIdsComposer = 92;
    public const uint StickyNoteComposer = 2545;
    public const uint RequestPoleNoteComposer = 1287;
    public const uint UserRemoveComposer = 3806;
    public const uint GetGuestRoomResultComposer = 3913;
    public const uint DoorbellComposer = 232;

    public const uint GiftWrappingConfigurationComposer = 42;
    public const uint GetRelationshipsComposer = 1746;
    public const uint FriendNotificationComposer = 1424;
    public const uint BadgeEditorPartsComposer = 2549;
    public const uint TraxSongInfoComposer = 2044;
    public const uint PostUpdatedComposer = 1075;
    public const uint UserUpdateComposer = 3124;
    public const uint MutedComposer = 3177;
    public const uint MarketplaceConfigurationComposer = 2680;
    public const uint CheckGnomeNameComposer = 2228;
    public const uint OpenBotActionComposer = 3667;
    public const uint FavouritesComposer = 465;
    public const uint TalentLevelUpComposer = 847;

    public const uint UserTagsComposer = 65514;
    public const uint CampaignComposer = 3710;
    public const uint BonusRareInfoComposer = 2031;
    public const uint RoomEventComposer = 1530;
    public const uint MarketplaceItemStatsComposer = 3760;
    public const uint IncomeRewardStatusComposer = 2;
    public const uint IncomeRewardClaimResponseComposer = 197;
    public const uint IncomeRewardNotificationComposer = 505;
    public const uint HabboSearchResultComposer = 2274;
    public const uint PetHorseFigureInformationComposer = 2270;
    public const uint PetInventoryComposer = 3863;
    public const uint PingComposer = 2881;
    public const uint RentableSpaceComposer = 3963;
    public const uint GetYouTubePlaylistComposer = 112;
    public const uint RespectNotificationComposer = 364;
    public const uint RecyclerPrizesComposer = 3658;
    public const uint RecyclerStatusComposer = 447;
    public const uint RecyclerFinishedComposer = 599;
    public const uint GetRoomBannedUsersComposer = 2282;
    public const uint RoomRatingComposer = 2794;
    public const uint JoinQueueComposer = 65499;
    public const uint MarketPlaceOwnOffersComposer = 2404;
    public const uint NestBreedingRequestComposer = 1306;
    public const uint EnforceRoomCategoryComposer = 3372;
    public const uint UserClassificationComposer = 1898;
    public const uint NestBreedingResultComposer = 935;
    public const uint NestBreedingSuccessComposer = 798;
    public const uint GoToBreedingNestFailureComposer = 473;
    public const uint SubmitBullyReportComposer = 1788;
    public const uint UserNameChangeComposer = 2398;
    public const uint FriendFurniStartConfirmationComposer = 2241;
    public const uint GuideReportingStatusComposer = 162;
    public const uint VoucherRedeemErrorComposer = 1367;
    public const uint PurchaseErrorComposer = 3594;
    public const uint CampaignCalendarDoorOpenedComposer = 1309;
    public const uint FriendListUpdateComposer = 573;

    public const uint UserFlatCatsComposer = 2875;
    public const uint UnbanUserFromRoomComposer = 1462;
    public const uint PetTrainingPanelComposer = 903;
    public const uint PetAddedToInventoryComposer = 1874;
    public const uint PetRemovedFromInventoryComposer = 700;
    public const uint PetLevelNotificationComposer = 3925;
    public const uint PetStatusUpdateComposer = 2017;
    public const uint PetLevelUpdateComposer = 521;
    public const uint PetBreedingResultComposer = 1127;
    public const uint PlantBreedingStateComposer = 1690;
    public const uint PetSupplementedNotificationComposer = 490;
    public const uint FlatAccessDeniedComposer = 3357;
    public const uint LatencyPingResponseComposer = 177;
    public const uint HabboUserBadgesComposer = 3478;
    public const uint HeightMapUpdateComposer = 361;
    public const uint HeightMapComposer = 3448;

    public const uint CanCreateRoomComposer = 1953;
    public const uint InstantMessageErrorComposer = 3186;
    public const uint GnomeBoxComposer = 1122;
    public const uint IgnoreStatusComposer = 1026;
    public const uint CustomFilterResultComposer = 1419;
    public const uint ModifyCustomFilterResultComposer = 631;
    public const uint BlockListComposer = 3834;
    public const uint BlockUserUpdateComposer = 210;
    public const uint PetInformationComposer = 386;
    public const uint NavigatorSearchResultSetComposer = 3428;
    public const uint ConcurrentUsersGoalProgressComposer = 1804;
    public const uint VideoOffersRewardsComposer = 3339;
    public const uint SanctionStatusComposer = 2688;
    public const uint MyReportStatusComposer = 701;
    public const uint CallForHelpResultComposer = 3695;
    public const uint CallForHelpReplyComposer = 1813;
    public const uint CallForHelpDisabledNotifyComposer = 1088;
    public const uint CallForHelpPendingCallsDeletedComposer = 3476;
    public const uint CfhSanctionComposer = 1401;
    public const uint ModeratorCautionComposer = 1802;
    public const uint UserBannedComposer = 3561;
    public const uint BanInfoComposer = 2076;
    public const uint GetYouTubeVideoComposer = 1350;
    public const uint CheckPetNameComposer = 1133;
    public const uint RespectPetNotificationComposer = 497;
    public const uint RoomOccupiedTilesComposer = 2730;
    public const uint GiftWrappingErrorComposer = 1851;
    public const uint PromoArticlesComposer = 27;
    public const uint AddExperiencePointsComposer = 2932;
    public const uint GetRoomFilterListComposer = 2667;
    public const uint GameAchievementListComposer = 3307;
    public const uint PromotableRoomsComposer = 1538;
    public const uint RoomEntryTileComposer = 2423;
    public const uint RoomEntryInfoComposer = 2567;
    public const uint RoomNotificationComposer = 251;
    public const uint ClubGiftsComposer = 1271;
    public const uint MOTDNotificationComposer = 1578;
    public const uint PopularRoomTagsResultComposer = 3351;
    public const uint NewConsoleMessageComposer = 275;
    public const uint ConsoleMessageHistoryComposer = 3703;
    public const uint RoomPropertyComposer = 3968;
    public const uint MarketPlaceOffersComposer = 2526;
    public const uint TalentTrackComposer = 3917;
    public const uint ProfileInformationComposer = 1262;
    public const uint BadgeDefinitionsComposer = 658;
    public const uint Game2WeeklyLeaderboardComposer = 3882;
    public const uint NameChangeUpdateComposer = 2533;
    public const uint RoomVisualizationSettingsComposer = 3621;
    public const uint MarketplaceMakeOfferResultComposer = 2243;
    public const uint FlatCreatedComposer = 455;
    public const uint BotInventoryComposer = 3725;
    public const uint LoadGameComposer = 65477;
    public const uint UpdateMagicTileComposer = 65486;
    public const uint MaintenanceStatusComposer = 1597;
    public const uint InfoHotelClosingComposer = 385;
    public const uint InfoHotelClosedComposer = 3397;
    public const uint LoginFailedHotelClosedComposer = 814;
    public const uint Game3WeeklyLeaderboardComposer = 3435;
    public const uint RoomMuteSettingsComposer = 468;
    public const uint RoomInviteComposer = 3825;
    public const uint FriendFurniOtherLockConfirmedComposer = 2624;
    public const uint FriendFurniCancelLockComposer = 2896;
    public const uint BroadcastMessageAlertComposer = 223;
    public const uint ModeratorMessageComposer = 2508;
    public const uint MarketplaceCancelOfferResultComposer = 2086;
    public const uint MarketplaceCancelAllOffersResultComposer = 1939;
    public const uint PetRespectFailedComposer = 3109;
    public const uint HotLooksComposer = 3792;
    public const uint BadgeInfoComposer = 3961;
    public const uint BadgeRequestStatusComposer = 614;
    // The number of the HTML5 client; the AIR client has no message for it.
    public const uint TeleportRelinkResultComposer = 425;
    public const uint MarketplaceBuyOfferResultComposer = 3793;
    public const uint NavigatorSettingsComposer = 2371;

    public const uint MessengerInitComposer = 1195;
    public const uint PollContentsComposer = 881;
    public const uint PollOfferComposer = 44;
    public const uint RoomUseHabbiconComposer = 3163;
    public const uint AllowedChatStylesComposer = 9340;
    public const uint CreatableRoomModelsComposer = 9341;
    public const uint UserHabbiconsComposer = 3299;
    public const uint UserHabbiconStatusChangedComposer = 1369;
    public const uint HabbiconShopDataComposer = 1496;
    public const uint HabbiconInfoComposer = 448;
    // Camera internal IDs; wire IDs are revision-specific.
    public const uint InitCameraComposer = 671;
    public const uint CameraStorageUrlComposer = 1577;
    public const uint CameraPurchaseOKComposer = 2864;
    public const uint CameraPublishStatusComposer = 947;
    public const uint CompetitionStatusComposer = 1795;
    public const uint ThumbnailStatusComposer = 1199;
    public const uint RewardTracksComposer = 110;
    public const uint RewardTrackClaimResultComposer = 1816;
    public const uint RewardTrackProgressComposer = 2480;
    public const uint RewardTrackPremiumPurchaseResultComposer = 3675;
    // Daily tasks.
    public const uint ActiveDailyTasksComposer = 2395;
    public const uint DailyTasksAddedComposer = 2694;
    public const uint DailyTaskUpdatedComposer = 201;
    public const uint HabboClubExtendOfferComposer = 1257;
    public const uint ClubGiftReceivedComposer = 2581;
    public const uint PickMonthlyClubGiftComposer = 855;
    // SnowStorm (AIR Game2).
    public const uint Game2GameDirectoryStatusComposer = 3772;
    public const uint Game2GameCreatedComposer = 2778;
    public const uint Game2InArenaQueueComposer = 569;
    public const uint Game2GameLongDataComposer = 116;
    public const uint Game2StartCounterComposer = 1719;
    public const uint Game2UserJoinedGameComposer = 2466;
    public const uint Game2UserLeftGameComposer = 1984;
    public const uint Game2StopCounterComposer = 3240;
    public const uint Game2GameStartedComposer = 2968;
    public const uint Game2EnterArenaComposer = 3222;
    public const uint Game2ArenaEnteredComposer = 1275;
    public const uint Game2EnterArenaFailedComposer = 789;
    public const uint Game2GameStatusComposer = 3294;
    public const uint Game2FullGameStatusComposer = 3270;
    public const uint Game2StageStartingComposer = 1515;
    public const uint Game2StageLoadComposer = 1710;
    public const uint Game2RejoinPreviousRoomComposer = 1315;
    public const uint Game2StageStillLoadingComposer = 334;
    public const uint Game2GameEndingComposer = 3070;
    public const uint Game2GameChatComposer = 827;
    public const uint Game2StageRunningComposer = 2189;
    public const uint Game2StageEndingComposer = 3894;
    public const uint Game2PlayerExitedGameArenaComposer = 6;
    public const uint Game2PlayerRematchesComposer = 2644;
    public const uint Game2JoiningGameFailedComposer = 2732;
    public const uint Game2StartingGameFailedComposer = 3488;
    public const uint Game2GameCancelledComposer = 2463;
    public const uint Game2GameNotFoundComposer = 3048;
    public const uint Game2UserBlockedComposer = 2353;
    public const uint Game2TotalLeaderboardComposer = 862;
    public const uint Game2FriendsLeaderboardComposer = 3628;
    public const uint Game2WeeklyFriendsLeaderboardComposer = 1048;
    public const uint Game2TotalGroupLeaderboardComposer = 127;
    public const uint Game2WeeklyGroupLeaderboardComposer = 1461;
    public const uint SnowWarGameTokensComposer = 3133;
    public const uint CraftableProductsComposer = 3015;
    public const uint CraftingRecipeComposer = 2913;
    public const uint CraftingResultComposer = 2783;
    public const uint CraftingRecipesAvailableComposer = 2125;
    // Room music
    public const uint JukeboxPlaylistComposer = 477;
    public const uint JukeboxPlaylistFullComposer = 2242;
    public const uint NowPlayingComposer = 2770;
    public const uint OfficialSongIdComposer = 1699;
    public const uint SoundMachinePlaylistComposer = 2939;
    public const uint SongDisksInventoryComposer = 1308;
    public const uint QuizDataComposer = 2381;
    public const uint QuizResultsComposer = 3468;
    public const uint CampaignCalendarDataComposer = 1091;
    public const uint WiredVariableInspectionDataComposer = 9483;
    public const uint WiredEnvironmentComposer = 1164;
    public const uint WiredUiOpenConfigurationComposer = 1148;
    public const uint WiredUiConfigurationComposer = 3878;
    public const uint WiredUiUpdateResultComposer = 2001;
    public const uint WiredUiShowComposer = 3169;
    public const uint WiredUiCloseComposer = 1101;
    public const uint WiredUiInputResultComposer = 725;
    // Cinematic Wired.
    public const uint CinematicWiredComposer = 891;
    public const uint WiredPlayTraxSoundComposer = 3003;
    public const uint AreaHideComposer = 664;
    public const uint ConfigurationItemStatesComposer = 3800;
    public const uint UserNftChatStylesComposer = 3466;
    public const uint RaidProtectionCapabilityComposer = 1961;
    public const uint WiredUserVariablesData64Composer = 9480;
    public const uint WiredVariableHolders64Composer = 9481;
    public const uint WiredVariableHoldersPage64Composer = 9482;
    // Wired chests and wired transactions; see reviews/chest-protocol-map.md.
    public const uint WiredChestOpenComposer = 1269;
    public const uint WiredChestSettingsUpdatedComposer = 2488;
    public const uint WiredChestUpgradeComposer = 2246;
    public const uint WiredChestCoinsComposer = 3136;
    public const uint WiredChestFurniChunkComposer = 389;
    public const uint WiredChestFurniUpdateComposer = 3866;
    public const uint WiredTransactionFailComposer = 3099;
    public const uint WiredTransactionSuccessComposer = 3008;
    public const uint WiredTradeErrorComposer = 2013;
    public const uint WiredChestTradeOpenComposer = 1511;
    public const uint WiredChestTradeItemsComposer = 1319;
    public const uint WiredChestTradeCancelledComposer = 1915;
    public const uint WiredChestTradeCompletedComposer = 2315;
    public const uint WiredTransactionLogListComposer = 1873;

    // October wired boxes.
    public const uint WiredFurniTransparencyComposer = 2517;
    public const uint WiredUserTransparencyComposer = 2693;
    public const uint WiredFurniHighlightComposer = 1476;
    public const uint WiredWebApiKeyComposer = 799;
    public const uint WiredVariableLeaderboardSnapshotComposer = 1559;
    public const uint WiredVariableLeaderboardChunkComposer = 3251;
    public const uint WiredLabelsComposer = 1889;
    public const uint WiredLabelsUpdateComposer = 3965;
    public const uint WiredLinkOpenComposer = 2590;
    public const uint WiredLinkConfigurationComposer = 1174;
    public const uint WiredLinkOperationResultComposer = 2915;
    public const uint WiredLinkConnectionsComposer = 3118;
    public const uint WiredLinkNetworkInvalidatedComposer = 3679;
    public const uint WiredUserHighlightComposer = 2073;
    public const uint WiredFurniVisualizationStateComposer = 429;
    public const uint WiredUserVisualizationStateComposer = 3926;
    public const uint ObjectRemoveConfirmComposer = 388;
    public const uint YouArePlayingGameComposer = 2897;
    public const uint WiredContractOpenComposer = 1228;
    public const uint WiredContractContentsComposer = 1732;
    public const uint WiredContractUpdateResultComposer = 2478;
    public const uint WiredClickFurniResponseComposer = 670;

    // Answers SelfDonateItem.
    public const uint SelfDonationResultComposer = 198;
    // Wired monitor.
    public const uint WiredRoomStatsComposer = 2936;
    public const uint WiredErrorLogsComposer = 1292;
    // Wired menu permissions, sent on room entry.
    public const uint WiredPermissionsComposer = 629;
    // Answers WiredGetVariablesForObject.
    public const uint WiredVariablesForObjectComposer = 2496;
    // Answers of the Variables tab's Highlight, Delete and Manage buttons.
    public const uint WiredAllVariableHoldersComposer = 1323;
    public const uint WiredUserVariablesListComposer = 1929;
    public const uint WiredUserPermanentVariablesComposer = 161;
    public const uint WiredSetUserPermanentVariableResultComposer = 2439;
    public const uint WiredMenuErrorComposer = 291;

    // Free product claims (cursed dragon adoption) and the new-feature promo expiry.
    public const uint HasClaimedProductResponseComposer = 2658;
    public const uint ClaimProductResultComposer = 3458;
    public const uint SecondsUntilComposer = 217;

    // The first visits of a new player.
    public const uint NoobnessLevelComposer = 2039;
    public const uint IsFirstLoginOfDayComposer = 613;
    public const uint SelectInitialRoomComposer = 240;
    public const uint NewUserExperienceGiftOfferComposer = 632;
    public const uint NewUserExperienceNotCompleteComposer = 1254;
    public const uint BotSkillListUpdateComposer = 2700;
    public const uint BotForceOpenContextMenuComposer = 1536;
    public const uint ElementPointerComposer = 99;

    public const uint CustomUserNotificationComposer = 1744;

    public const uint MysteryBoxKeysComposer = 653;
    public const uint ShowMysteryBoxWaitComposer = 3692;
    public const uint CancelMysteryBoxWaitComposer = 2638;
    public const uint GotMysteryBoxPrizeComposer = 3220;

    public const uint RentableSpaceRentOkComposer = 3937;
    public const uint RentableSpaceRentFailedComposer = 359;
    public const uint FurniRentOrBuyoutOfferComposer = 3528;
    public const uint PurchaseNotAllowedComposer = 1284;
    public const uint LimitedOfferAppearingNextComposer = 3685;
    public const uint LtdRaffleEnteredComposer = 2610;
    public const uint LtdRaffleResultComposer = 1207;
    public const uint LimitedEditionSoldOutComposer = 3600;

    public const uint TalentTrackLevelComposer = 3922;

    public const uint GuideOnDutyStatusComposer = 225;
    public const uint GuideSessionAttachedComposer = 706;
    public const uint GuideSessionStartedComposer = 3514;
    public const uint GuideSessionMessageComposer = 2964;
    public const uint GuideSessionPartnerIsTypingComposer = 529;
    public const uint GuideSessionRequesterRoomComposer = 3580;
    public const uint GuideSessionInvitedToGuideRoomComposer = 3875;
    public const uint GuideSessionEndedComposer = 3232;
    public const uint GuideSessionDetachedComposer = 3194;
    public const uint GuideSessionErrorComposer = 2032;
    public const uint GuideTicketResolutionComposer = 3205;

    public const uint ChatReviewSessionOfferedToGuideComposer = 904;
    public const uint ChatReviewSessionStartedComposer = 3100;
    public const uint ChatReviewSessionVotingStatusComposer = 2082;
    public const uint ChatReviewSessionResultsComposer = 3378;
    public const uint ChatReviewSessionDetachedComposer = 1776;

    // The line of a full room, and the players who only watch it.
    public const uint RoomQueueStatusComposer = 1828;
    public const uint YouAreSpectatorComposer = 2987;
    public const uint YouAreNotSpectatorComposer = 3438;
    public const uint RaidProtectionSettingsComposer = 2828;
    public const uint RaidProtectionSettingsResultComposer = 1665;

    // Community goals and room competitions.
    public const uint CommunityGoalProgressComposer = 2079;
    public const uint CommunityGoalHallOfFameComposer = 1397;
    public const uint CommunityVoteReceivedComposer = 3096;
    public const uint CompetitionEntrySubmitResultComposer = 1525;
    public const uint CompetitionVotingInfoComposer = 2065;
    public const uint CompetitionRoomsDataComposer = 2264;
    public const uint IsUserPartOfCompetitionComposer = 2446;
    public const uint GuestRoomSearchResultComposer = 2884;

    // Daily and seasonal quests.
    public const uint QuestDailyComposer = 696;
    public const uint SeasonalQuestsComposer = 2519;
    public const uint SeasonalCalendarDailyOfferComposer = 2901;

    // Achievement challenges in furni and treasure hunts.
    public const uint AchievementResolutionsComposer = 1855;
    public const uint AchievementResolutionProgressComposer = 2476;
    public const uint AchievementResolutionCompletedComposer = 872;
    public const uint TreasureHuntUpdateComposer = 1383;
    public const uint TreasureHuntFailComposer = 1843;
    public const uint TreasureHuntFirstWinnerComposer = 3978;
}
