using System.Buffers.Binary;
using System.Collections;
using System.Globalization;
using System.Text;
using OpenTaan.Protocol;

namespace OpenTaan.Tests.Conformance;

/// <summary>
/// Reads a body by the layout the contract declares for it, without any codec, and
/// compares each field with what a codec decoded from the same body.
/// </summary>
/// <remarks>
/// <para>
/// Fields are paired with the decoded record's constructor parameters by position:
/// a codec's record lists its fields in wire order. Pairing by position rather than by
/// name lets a codec name a field for what it is, and still catches a field read and
/// written in the same wrong place, because the value found there is then another
/// field's.
/// </para>
/// <para>
/// Objects are read by the layout declared for the class their id names, whether they
/// sit in a list or in a field of their own, so nested layouts are checked as well. A
/// declared type this does not know fails the test rather than being skipped, so a new
/// layout cannot go unchecked.
/// </para>
/// <para>
/// A few fields are declared only as an object, with no layout of their own: a value
/// written inline, with no id. Their layouts are given in <see cref="InlineObjects"/>,
/// read from the client's own writer, and each of their parts is paired with the next
/// constructor parameter. Computed fields, which the contract gives only as an
/// expression, are read by the layouts in <see cref="ComputedParts"/>, from the client's
/// own writer too.
/// </para>
/// <para>
/// Some classes have no usable declaration at all: the contract lists none of their
/// fields, or lists them only as bytes it computes, because their layout depends on
/// their own values, or declares them in a way the client does not read them. Others
/// are declared, but their records derive a field rather than carry it, as a reward's
/// kind. Those are read by <see cref="ClientLayouts"/>, written from the client's own
/// reader and apart from the codecs, and each part read is compared with the decoded
/// object's property of the name it is read for, since their records do not follow the
/// wire field for field. A packet with a client layout is checked by it whether or not
/// the contract declares its fields; see <see cref="HasClientLayout"/>.
/// </para>
/// </remarks>
internal static class DeclaredLayout
{
    // The parts of each inline object, by the wire name of the class that holds it and
    // the field's name.
    private static readonly Dictionary<(string Class, string Field), string[]> InlineObjects = new()
    {
        [("PcGamePlay_SetGhostPos", "position")] = ["i32", "i32"],
        [("PcGamePlay_SetGhostTarget", "target")] = ["i32", "i32"],
        [("GameSlotPlayInfo", "pos")] = ["i32", "i32"],
        [("GhostMove", "src_pos")] = ["i32", "i32"],
        [("GhostMove", "tgt_pos")] = ["i32", "i32"],
        [("PcGamePlay_PassTurn", "position")] = ["i32", "i32"],
        [("PcGamePlay_Move", "position")] = ["i32", "i32"],
        [("PcGamePlay_SetPos", "position")] = ["i32", "i32"],
        [("PcGamePlay_DeathByDrop", "position")] = ["i32", "i32"],
        [("PcGamePlay_MakeGhost", "position")] = ["i32", "i32"],
        [("GameScenarioCommand_Weapon", "impact_pos")] = ["i32", "i32"],
        [("GameScenarioCommand_Guided", "impact_pos")] = ["i32", "i32"],
        [("GameScenarioCommand_Guided", "guided_target")] = ["i32", "i32"],
        [("GameScenarioCommand_Fire", "impact_pos")] = ["i32", "i32"],
        [("GameScenarioCommand_Fire", "explosion_pos")] = ["i32", "i32"],
        [("GameScenarioCommand_Fire", "landing_pos")] = ["i32", "i32"],
        [("GameScenarioCommand_MakeItemBox", "spawn_position")] = ["i32", "i32"],
    };

    // Objects written inline, with no id, that a codec keeps as one record: each part is
    // paired with the next of that record's constructor parameters, by the wire name of
    // the class that holds the object and the field's name.
    private static readonly Dictionary<(string Class, string Field), string[]> InlineRecords = new()
    {
        // The client's report on its own code, at the end of a shot.
        [("PcGamePlay_Scenario", "server_connection_info")] = ["u32", "u32", "u8", "u32", "u32", "u32"],
    };

    // The parts some computed fields are written as, by the expression the contract
    // gives them; each is paired with the parts of the next constructor parameter.
    private static readonly Dictionary<string, string[]> ComputedParts = new(StringComparer.Ordinal)
    {
        // The client's report on its own code, at the end of a room request.
        ["encode(server_connection_info)"] = ["u32", "u32", "u8", "u32", "u32", "u32"],
    };

    // The computed fields that are an object with its own id, read by that object's layout.
    private static readonly HashSet<string> ComputedObjects = new(StringComparer.Ordinal)
    {
        "encode(game_session_info)",
        "encode(row)",
    };

    // The classes with no usable declaration, by wire name, read as the client reads them.
    private static readonly Dictionary<string, Action<Walk>> ClientLayouts = new(StringComparer.Ordinal)
    {
        ["GameSessionInfo"] = RoomRecord,
        ["GameSessionInfoPack"] = RoomListEntry,
        ["GameSlotInfo"] = RoomSlot,
        ["CharacterAppear"] = Appearance,
        ["PqGameSession_StartGame"] = _ => { },
        ["PqGameSession_ChiefDecision"] = _ => { },
        ["PqGameSession_ChallengeChief"] = request => request.Number("u32", "CharacterId"),
        ["PqGameSession_CancelChief"] = request => request.Number("u32", "CharacterId"),
        ["PcGameSession_StartGame"] = MatchStart,
        ["PqGameSessionReportEnemies"] = EnemyReport,
        ["PcGamePlay_LoadingDone"] = LoadingReport,
        ["PqGameSession_StartMissionLevel"] = LevelRequest,
        ["PqGameSession_MissionLevelReady"] = level => level.Number("u8", "Level"),
        ["PcGamePlay_TurnStart"] = TurnStart,
        ["PcGamePlay_TurnEnd"] = TurnEnd,
        ["PqGamePlay_MakeGhost"] = ghost => ghost.Number("u8", "SlotIndex"),
        ["PcGamePlay_SpendItem"] = SpendReport,
        ["PcGamePlay_EatItemBox"] = ItemCatch,
        ["PcGamePlay_EatBonusItem"] = ItemCatch,
        ["GameRewardExp"] = ExperienceReward,
        ["GameRewardGold"] = GoldReward,
        ["PqAcceptMail"] = claim =>
        {
            claim.Number("u8", "Slot");
            claim.Number("u32", "MailId");
            claim.Objects("Attachments");
        },
        ["MailAttachGold"] = gold =>
        {
            gold.Number("u32", "AttachmentId");
            gold.Unpaired("u8");
            gold.Number("u32", "Parameter");
            gold.Number("u32", "Amount");
        },
        ["MailAttachItem"] = ItemAttachment,
        ["Inventory"] = InventoryRecord,
        ["PcExpiredItem"] = ExpiredItems,
        ["PqShopBuyItem"] = ShopBuy,
        ["PcShopGiftItem"] = ShopGift,
        ["PrShopGiftItem"] = reply => reply.Number("u8", "Result"),
        ["PcSetBingoCardList"] = list =>
        {
            list.Number("u8", "CharacterSlot");
            list.Objects("Cards");
            list.EnterEnvelope();
            list.Objects("Details");
        },
        ["PcAddBingoCard"] = added =>
        {
            added.Number("u8", "CharacterSlot");
            added.Object("Card");
            added.Object("Detail");
        },
        ["BingoCardDetail"] = detail =>
        {
            detail.Number("u32", "CardId");
            detail.Object("Reward");
            detail.Objects("Cells");
        },
        ["PrFillBingoCell"] = BingoFillReply,
        ["PrRewardBingoCard"] = BingoClaimReply,
        ["PrDeleteBingoCard"] = BingoDeleteReply,
        ["QqReward"] = QuestClaim,
        ["QrReward"] = QuestClaimReply,
        ["QuestInfo"] = QuestRecord,
        ["QOjtParamGameMap"] = map => MatchObjective(map, "MapId"),
        ["QOjtParamGameWeapon"] = weapon => MatchObjective(weapon, "WeaponId"),
        ["QOjtParamGameType"] = mode =>
        {
            MatchObjective(mode, "Mode");
            mode.Number("u8", "TeamSize");
        },
        ["QOjtParamEmotion"] = emotion =>
        {
            ObjectiveHead(emotion);
            emotion.Number("u16", "Field14");
            emotion.Number("u32", "EmotionId");
            emotion.Number("u16", "Players");
        },
        ["QOjtParamFriend"] = friend =>
        {
            ObjectiveHead(friend);
            friend.Number("u32", "Condition");
            friend.Number("u32", "CharacterId");
        },
        ["QOjtParamEatItemBox"] = box =>
        {
            ObjectiveHead(box);
            box.Number("u8", "Catch");
        },
        ["QOjtParamKillEnemy"] = ObjectiveHead,
        ["QOjtParamGuildPoint"] = ObjectiveHead,
        ["QOjtParamAchieveLevel"] = level =>
        {
            ObjectiveHead(level);
            level.Number("u32", "Level");
        },
        ["PcFriendList"] = list => list.CountedEach("Friends", FriendRow),
        ["PcFriendState"] = FriendState,
        ["PrAddFriend"] = FriendAddReply,
        ["PcGameAgentList"] = list => list.CountedEach("Entries", AgentEntry),
        ["PqLoginAgent"] = AgentLogin,
        ["PrUserInfo"] = UserInfoReply,
        ["PcSoulMate_AddSoulMate"] = SoulMateList,
        ["PcSoulMate_TellLogInOut"] = SoulMatePresence,
        ["PcSoulMate_UpdateMateInfo"] = SoulMateUpdate,
        ["PcSoulMate_UpdateBonusSetting"] = SoulMateBonusSetting,
        ["GuildInfo"] = GuildRecord,
        ["PcNotifyConnect"] = MembersOnline,
        ["PrRankUserInfo"] = UserInfoReply,
    };

    /// <summary>Whether the class of this wire name is read by a layout written from the client's own reader.</summary>
    public static bool HasClientLayout(string wireName) => ClientLayouts.ContainsKey(wireName);

    /// <summary>Every place where <paramref name="decoded"/> disagrees with the declared layout of <paramref name="body"/>.</summary>
    /// <param name="body">The body, its packet's id first.</param>
    /// <param name="decoded">What a codec decoded from it.</param>
    /// <param name="classes">Every class the contract names, by registry id, whether or not it declares its fields.</param>
    public static IReadOnlyList<string> Mismatches(
        byte[] body,
        object decoded,
        IReadOnlyDictionary<uint, ClassSpec> classes)
    {
        var failures = new List<string>();
        var cursor = new Cursor(body);
        CompareObject(cursor, decoded, classes, decoded.GetType().Name, failures);

        if (cursor.Offset != body.Length)
        {
            failures.Add($"{decoded.GetType().Name}: the declared layout ends {body.Length - cursor.Offset} bytes before the body");
        }

        return failures;
    }

    private static void CompareObject(
        Cursor cursor,
        object decoded,
        IReadOnlyDictionary<uint, ClassSpec> classes,
        string path,
        List<string> failures)
    {
        var start = cursor.Offset;
        var id = cursor.UInt32();
        var spec = classes.GetValueOrDefault(id)
            ?? throw new InvalidOperationException($"{path}: the object at byte {start} names a class the contract does not know");

        if (ClientLayouts.TryGetValue(spec.WireName, out var layout))
        {
            layout(new Walk(cursor, decoded, path, classes, failures));
            return;
        }

        if (spec.Fields.Count == 0)
        {
            throw new InvalidOperationException($"{path}: no layout is declared for the object at byte {start}");
        }

        var parameters = Positional(decoded);
        var position = 0;
        uint? computedCount = null;

        foreach (var field in spec.Fields.Where(field => field.Name != "registry_id"))
        {
            if (field.Source == "computed" && field.Type != "bytes")
            {
                computedCount = (uint)cursor.Number(field.Type);
                continue;
            }

            if (position == parameters.Count)
            {
                // A codec that supports a list only while it is empty has no parameter for it.
                if (IsList(field.Type) && cursor.Count(field.Type, computedCount) == 0)
                {
                    continue;
                }

                throw new InvalidOperationException($"{path}: {decoded.GetType().Name} has no parameter for '{field.Name ?? field.Expr}'");
            }

            var (name, value) = parameters[position++];
            var where = $"{path}.{name}";

            switch (field.Type)
            {
                case "bytes" when field.Expr is { } expr && ComputedObjects.Contains(expr):
                    CompareObject(cursor, value ?? throw new InvalidOperationException($"{where} is null"), classes, where, failures);
                    break;

                case "bytes":
                    var computed = ComputedParts.GetValueOrDefault(field.Expr ?? string.Empty)
                        ?? throw new InvalidOperationException($"{path}: no layout is known for the computed '{field.Expr}'");
                    if (!CompareParts(cursor, computed, value, where, failures))
                    {
                        return;
                    }

                    break;

                case "object" when InlineRecords.TryGetValue((spec.WireName, field.Name!), out var recordParts):
                    if (!CompareParts(cursor, recordParts, value, where, failures))
                    {
                        return;
                    }

                    break;

                case "object" when !InlineObjects.ContainsKey((spec.WireName, field.Name!)):
                    // An object with an id of its own, read by its own class's layout.
                    CompareObject(cursor, value ?? throw new InvalidOperationException($"{where} is null"), classes, where, failures);
                    break;

                case "object":
                    var parts = InlineObjects[(spec.WireName, field.Name!)];
                    Expect(where, cursor.Number(parts[0]), AsNumber(value), failures);
                    foreach (var part in parts.Skip(1))
                    {
                        if (position == parameters.Count)
                        {
                            throw new InvalidOperationException($"{path}: {decoded.GetType().Name} has no parameter for part of '{field.Name}'");
                        }

                        var (partName, partValue) = parameters[position++];
                        Expect($"{path}.{partName}", cursor.Number(part), AsNumber(partValue), failures);
                    }

                    break;

                case "str_u32":
                    Expect(where, cursor.Utf16String(), value as string, failures);
                    break;

                case "u8_list_u32" or "u16_list_u32" or "u32_list_u32":
                    var elementType = field.Type[..field.Type.IndexOf('_', StringComparison.Ordinal)];
                    var numbers = Enumerable.Range(0, (int)cursor.UInt32()).Select(_ => cursor.Number(elementType)).ToArray();
                    Expect(where, numbers, Elements(value).Select(AsNumber).ToArray(), failures);
                    break;

                case "object_list_u32" or "object_list":
                    var count = cursor.Count(field.Type, computedCount);
                    var elements = Elements(value).ToArray();
                    if (elements.Length != count)
                    {
                        failures.Add($"{where}: declared {count} objects, decoded {elements.Length}");
                        return;
                    }

                    for (var index = 0; index < elements.Length; index++)
                    {
                        CompareObject(cursor, elements[index]!, classes, $"{where}[{index}]", failures);
                    }

                    break;

                default:
                    Expect(where, cursor.Number(field.Type), AsNumber(value), failures);
                    break;
            }
        }

        if (position != parameters.Count)
        {
            failures.Add($"{path}: the declared layout has no field for {parameters[position].Name}");
        }
    }

    // Reads parts and pairs each with the next constructor parameter of value, a record kept
    // as one parameter; false, with the failure recorded, when their counts differ.
    private static bool CompareParts(Cursor cursor, string[] parts, object? value, string where, List<string> failures)
    {
        var decodedParts = Positional(value ?? throw new InvalidOperationException($"{where} is null"));
        if (decodedParts.Count != parts.Length)
        {
            failures.Add($"{where}: the layout has {parts.Length} parts, the codec {decodedParts.Count}");
            return false;
        }

        for (var index = 0; index < parts.Length; index++)
        {
            Expect($"{where}.{decodedParts[index].Name}", cursor.Number(parts[index]), AsNumber(decodedParts[index].Value), failures);
        }

        return true;
    }

    // The end of a turn: its slot and seed, then a gauge change it may carry.
    private static void TurnEnd(Walk end)
    {
        end.Number("u8", "TurnSlot");
        end.Number("u32", "TurnSeed");
        TeamGauge(end);
    }

    // The items a shot spent: the slot, the team and the ghost team, then a counted list of
    // each item and how it was spent, with no id of their own.
    private static void SpendReport(Walk spend)
    {
        spend.Number("u8", "SlotIndex");
        spend.Number("u8", "Team");
        spend.Number("u8", "GhostTeam");
        spend.CountedEach("Items", item =>
        {
            item.Number("u16", "ItemId");
            item.Number("u8", "Kind");
        });
    }

    // A box caught, or a bonus: the slot, the catch as a step with an id of its own, then a
    // gauge change it may carry.
    private static void ItemCatch(Walk caught)
    {
        caught.Number("u8", "SlotIndex");
        caught.Object("Catch");
        TeamGauge(caught);
    }

    // A gauge change follows a flag of 1, and nothing follows a flag of 0.
    private static void TeamGauge(Walk walk)
    {
        if (walk.Unpaired("u8") == 1)
        {
            walk.Object("TeamGauge");
        }
        else
        {
            walk.Absent("TeamGauge");
        }
    }

    // A room record. A status of 0 means no room, and nothing follows it.
    private static void RoomRecord(Walk room)
    {
        room.Number("u16", "RoomNumber");
        if (room.Number("u8", "Status") == 0)
        {
            return;
        }

        room.Number("u8", "Grade");
        room.Text("Name");
        room.Number("u8", "GameType");
        room.Number("u16", "GameMode");
        room.Number("u8", "ChanceMode");
        room.Number("u8", "CurrentPlayers");
        room.Number("u8", "MaxPlayers");
        Password(room);
        room.Number("u16", "MapId");
    }

    // One entry of the lobby's room list: a mask, the room number, then the fields the
    // mask names, in the list's own order, which is not the record's.
    private static void RoomListEntry(Walk entry)
    {
        var mask = entry.Unpaired("u16");
        entry.Number("u16", "RoomNumber");
        if ((mask & 0x8000) != 0)
        {
            entry.Absent("Room");
            return;
        }

        entry.Into("Room", room =>
        {
            if ((mask & 0x001) != 0)
            {
                room.Number("u8", "Status");
            }

            if ((mask & 0x200) != 0)
            {
                room.Number("u8", "Grade");
            }

            if ((mask & 0x002) != 0)
            {
                room.Text("Name");
            }

            if ((mask & 0x100) != 0)
            {
                room.Number("u8", "GameType");
            }

            if ((mask & 0x004) != 0)
            {
                room.Number("u16", "GameMode");
            }

            if ((mask & 0x080) != 0)
            {
                room.Number("u8", "ChanceMode");
            }

            if ((mask & 0x008) != 0)
            {
                room.Number("u8", "CurrentPlayers");
            }

            if ((mask & 0x010) != 0)
            {
                room.Number("u8", "MaxPlayers");
            }

            if ((mask & 0x040) != 0)
            {
                room.Number("u16", "MapId");
            }

            if ((mask & 0x020) != 0)
            {
                Password(room);
            }
        });
    }

    // A flag, and the password only when it is set.
    private static void Password(Walk room)
    {
        if (room.Unpaired("u8") != 0)
        {
            room.Text("Password");
        }
        else
        {
            room.Absent("Password");
        }
    }

    // A room's slot. Only an occupied one carries more than its index and status: the
    // character, then its appearance and its item options, each behind a presence flag.
    private static void RoomSlot(Walk slot)
    {
        slot.Number("u8", "SlotIndex");
        if (slot.Number("u8", "Status") <= 1)
        {
            slot.Absent("Occupant");
            return;
        }

        slot.Into("Occupant", occupant =>
        {
            occupant.Number("u32", "PlayerId");
            occupant.Number("u32", "CharacterId");
            occupant.Text("Name");
            occupant.Text("GuildName");
            occupant.Number("u16", "Level");
            occupant.Number("u8", "Team");
            if (occupant.Unpaired("u8") != 0)
            {
                occupant.Object("Appearance");
            }
            else
            {
                occupant.Absent("Appearance");
            }

            occupant.Number("u16", "WeaponId");
            if (occupant.Unpaired("u8") != 0)
            {
                Options(occupant);
            }
            else
            {
                occupant.Absent("Options");
            }
        });
    }

    // An item attached to a letter: the head every attachment has, then the item.
    private static void ItemAttachment(Walk item)
    {
        item.Number("u32", "AttachmentId");
        item.Unpaired("u8");
        item.Number("u32", "Parameter");
        item.Number("u32", "ItemId");
        item.Number("u16", "Quantity");
        item.Number("u16", "Field1A");
        item.Number("u16", "Variant1");
        item.Number("u16", "Variant2");
        item.Number("u16", "Variant3");
    }

    // An inventory: its type and two bytes, then its items, each written inline, with no id,
    // and ending in its options behind a presence flag.
    private static void InventoryRecord(Walk inventory)
    {
        inventory.Number("u32", "InventoryTypeId");
        inventory.Number("u8", "Category");
        inventory.Number("u8", "SlotType");
        inventory.CountedEach("Items", item =>
        {
            item.Number("u64", "ItemUid");
            item.Number("u8", "Position");
            item.Number("u32", "ItemId");
            item.Number("u16", "Quantity");
            item.Number("u8", "Field12");
            item.Number("u32", "ExpiresAt");
            item.Number("u16", "Variant1");
            item.Number("u16", "Variant2");
            item.Number("u16", "Variant3");
            if (item.Unpaired("u8") != 0)
            {
                Options(item);
            }
            else
            {
                item.Absent("Options");
            }
        });
    }

    // An item's options: an object holding the list, then each option as an object of the
    // class its type belongs to, which the byte after the type repeats.
    private static void Options(Walk owner)
    {
        owner.ClassId("OptionList");
        owner.Into("Options", options => options.CountedEach("Options", option =>
        {
            var classId = option.Unpaired("u32");
            var isBonus = option.Number("u8", "Type") >= 100;
            if (classId != RegistryIds.Of(isBonus ? "IoBonus" : "IoAbility") || option.Unpaired("u8") != (isBonus ? 1ul : 0ul))
            {
                option.Fail("is not of the class its type belongs to");
            }

            option.Number("f32", "Value");
        }));
    }

    // The items that have expired: the slot, then every item's id, then every item's date.
    private static void ExpiredItems(Walk expired)
    {
        expired.Number("u8", "CharacterSlot");
        expired.CountedColumn("u32", "Items", "ItemId");
        expired.CountedColumn("u32", "Items", "ExpiredAt");
    }

    // The answers to the bingo requests: the slot, then a status that is 0 when it was done,
    // and only then what it was done to.
    private static void BingoFillReply(Walk reply)
    {
        reply.Number("u8", "CharacterSlot");
        var status = reply.Unpaired("u8");
        reply.Number("u8", "Position");
        ObjectWhenDone(reply, status, "Card");
    }

    private static void BingoClaimReply(Walk reply)
    {
        reply.Number("u8", "CharacterSlot");
        var status = reply.Unpaired("u8");
        reply.Number("u32", "CardId");
        ObjectWhenDone(reply, status, "Reward");
    }

    private static void BingoDeleteReply(Walk reply)
    {
        reply.Number("u8", "CharacterSlot");
        if (reply.Unpaired("u8") == 0)
        {
            reply.Number("u32", "CardId");
        }
        else
        {
            reply.Absent("CardId");
        }
    }

    private static void ObjectWhenDone(Walk reply, ulong status, string property)
    {
        if (status == 0)
        {
            reply.Object(property);
        }
        else
        {
            reply.Absent(property);
        }
    }

    // With no choice, every bit of the index is set and the whole entry in the reply is zero.
    private static void QuestClaim(Walk claim)
    {
        claim.Number("u8", "CharacterSlot");
        claim.Number("u32", "QuestId");
        if (claim.Present("ChoiceIndex", sizeof(uint), 0xFF))
        {
            claim.Number("u32", "ChoiceIndex");
        }
    }

    private static void QuestClaimReply(Walk reply)
    {
        reply.Number("u8", "CharacterSlot");
        reply.Number("u32", "QuestId");
        reply.Number("u8", "Status");
        if (reply.Present("Choice", 12, 0))
        {
            reply.Into("Choice", QuestRewardEntry);
        }
    }

    // Both reward lists are written inline. Each objective has its own class.
    private static void QuestRecord(Walk quest)
    {
        quest.Number("u32", "QuestId");
        quest.Text("Title");
        quest.Number("u8", "SortGroup");
        quest.Number("u8", "IsEvent");
        quest.Text("Description");
        quest.Number("u16", "Order");
        quest.Number("u32", "Field1C");
        quest.Number("u8", "Field20");
        quest.CountedEach("Rewards", QuestRewardEntry);
        quest.CountedEach("Choices", QuestRewardEntry);
        quest.Objects("Objectives");
        quest.Number("u8", "CurrentStep");
    }

    private static void QuestRewardEntry(Walk reward)
    {
        reward.Number("u8", "Kind");
        reward.Number("u32", "ItemIdOrAmount");
        reward.Number("u16", "Quantity");
        reward.Number("u32", "Expires");
        reward.Number("u8", "Gender");
    }

    private static void ObjectiveHead(Walk objective)
    {
        objective.Number("u8", "Field08");
        objective.Number("u8", "Kind");
        objective.Number("u8", "Step");
        objective.Number("u16", "Count");
        objective.Number("u16", "Target");
        objective.Number("u32", "Field10");
    }

    private static void MatchObjective(Walk objective, string property)
    {
        ObjectiveHead(objective);
        objective.Number("u8", "MustWin");
        objective.Number("u16", property);
    }

    // A buy: the slot, the character, the wear flag, the row and its price, then where each
    // of the row's two items goes.
    private static void ShopBuy(Walk buy)
    {
        buy.Number("u8", "CharacterSlot");
        buy.Number("u32", "CharacterId");
        buy.Number("u8", "WearsAfterBuying");
        buy.Number("u32", "ShopItemId");
        buy.Number("u32", "Price");
        foreach (var property in (string[])["FirstItem", "SecondItem"])
        {
            buy.Into(property, target =>
            {
                target.Number("u32", "InventoryTypeId");
                target.Number("u8", "PartPosition");
                target.Number("u32", "ItemInventoryTypeId");
                target.Number("u16", "Variant1");
                target.Number("u16", "Variant2");
                target.Number("u16", "Variant3");
            });
        }
    }

    // A gift: the slot, the sender and the recipient, each an id and a name, the two totals,
    // the message, then the rows given, each an object of its own.
    private static void ShopGift(Walk gift)
    {
        gift.Number("u8", "CharacterSlot");
        gift.Number("u32", "SenderId");
        gift.Text("SenderName");
        gift.Number("u32", "RecipientId");
        gift.Text("RecipientName");
        gift.Number("u32", "GoldTotal");
        gift.Number("u32", "CashTotal");
        gift.Text("Message");
        gift.Objects("Items");
    }

    // A character's appearance: three fields, sixteen parts, and a presence flag for an
    // object the codecs never carry.
    private static void Appearance(Walk appearance)
    {
        appearance.Number("u8", "Gender");
        appearance.Number("u32", "Field08");
        appearance.Number("u16", "Field0C");
        appearance.Each("Slots", 16, part =>
        {
            part.Number("u32", "ItemId");
            part.Number("u16", "Variant1");
            part.Number("u16", "Variant2");
            part.Number("u16", "Variant3");
        });

        if (appearance.Unpaired("u8") != 0)
        {
            appearance.Fail("carries an object after its parts, which no codec reads");
        }
    }

    // The start of a match: the map, each player's starting values as an object of its
    // own, the wind, a value, a captain for each team number, and the mission's seed.
    private static void MatchStart(Walk start)
    {
        start.Number("u16", "MapId");
        start.Objects("Players");
        start.Number("u32", "Wind");
        start.Number("u16", "Field24");
        start.Numbers("u8", "CaptainSlots", 3);
        start.Number("u32", "MissionSeed");
    }

    // A client's report of its enemies: a counted list of pairs, with no id of their own.
    private static void EnemyReport(Walk report) =>
        report.CountedEach("Enemies", enemy =>
        {
            enemy.Number("u32", "CharacterId");
            enemy.Number("u32", "Value");
        });

    // A client's report that it has loaded: a one-byte count, then each character's slot
    // and position, with no id of their own, whatever the contract declares.
    private static void LoadingReport(Walk report)
    {
        var count = (int)report.Unpaired("u8");
        report.Each("Characters", count, character =>
        {
            character.Number("u8", "SlotIndex");
            character.Number("i32", "X");
            character.Number("i32", "Y");
        });
    }

    // A client's request for a mission level: the level, its turn limit and kill target, and
    // whether its enemies take turns.
    private static void LevelRequest(Walk request)
    {
        request.Number("u8", "Level");
        request.Number("u32", "TurnLimit");
        request.Number("u32", "KillTarget");
        request.Number("u8", "WantsEnemyTurns");
    }

    // The start of a turn: its slot and values, the item boxes taken off, the ghosts'
    // moves and the health changes as objects of their own, the drop quality, a share for
    // each team number, and a mission's turn count.
    private static void TurnStart(Walk turn)
    {
        turn.Number("u8", "TurnSlot");
        turn.Number("u8", "Field11");
        turn.Number("u32", "Wind");
        turn.Number("u16", "AmmoAddition");
        turn.Number("u8", "ItemBoxBudget");
        turn.CountedNumbers("u64", "RemovedItemBoxes");
        turn.Objects("GhostMoves");
        turn.Objects("HpUpdates");
        turn.Number("u32", "DropQuality");
        turn.Numbers("u32", "DropQualityByTeam", 3);
        turn.Number("u16", "MissionTurnCount");
    }

    // A reward of experience: the fields every reward has, its kind derived by the record
    // from its class, then the experience.
    private static void ExperienceReward(Walk reward)
    {
        RewardHead(reward);
        reward.Number("u32", "Amount");
    }

    // A reward of gold: the fields every reward has, then the gold and a game room's bonus card.
    private static void GoldReward(Walk reward)
    {
        RewardHead(reward);
        reward.Number("u32", "Amount");
        reward.Number("u8", "HasPcRoomBonusCard");
        reward.Number("u32", "PcRoomBonusGold");
    }

    private static void RewardHead(Walk reward)
    {
        reward.Text("Name");
        reward.Number("u8", "RewardType");
        reward.Number("u32", "CharacterId");
    }

    private static void FriendState(Walk state)
    {
        state.Number("u32", "CharacterId");
        state.InvertedFlag("IsOnline");
        state.Text("Location");
    }

    private static void FriendAddReply(Walk reply)
    {
        reply.Number("u8", "Result");
        reply.Into("Friend", FriendRow);
    }

    private static void FriendRow(Walk friend)
    {
        friend.Number("u32", "FriendRecordId");
        friend.Number("u32", "CharacterId");
        friend.Text("CharacterName");
        friend.Text("GuildName");
        friend.InvertedFlag("IsOnline");
        friend.Number("u8", "Status");
        friend.Number("u32", "GroupId");
        friend.Text("Location");
        friend.Number("u8", "IsBlocked");
        friend.Number("u32", "Level");
    }

    private static void AgentEntry(Walk agent)
    {
        agent.Text("Name");
        agent.Number("u32", "Key");
        agent.Into("ServerAddress", AgentAddress);
    }

    private static void AgentLogin(Walk login)
    {
        login.Number("u32", "AccountId");
        login.Number("u32", "CharacterId");
        login.Number("u32", "PlayerId");
        login.Into("ServerAddress", AgentAddress);
    }

    private static void AgentAddress(Walk address)
    {
        address.Number("u32", "Address");
        address.Number("u16", "Port");
    }

    // A character and its appearance, each an object of its own behind a presence flag, then
    // the name and score of the character's team.
    private static void UserInfoReply(Walk reply)
    {
        foreach (var property in (string[])["Character", "Appearance"])
        {
            if (reply.Unpaired("u8") != 0)
            {
                reply.Object(property);
            }
            else
            {
                reply.Absent(property);
            }
        }

        reply.Text("TeamName");
        reply.Number("u32", "TeamScore");
    }

    private static void SoulMateList(Walk list)
    {
        list.CountedEach("MateInfos", SoulMateRow);
        list.Objects("Appearances");
        list.CountedNumbers("u32", "OnlineMateIds");
        list.CountedTexts("OnlineStatusTexts");
        list.CountedTexts("OnlineStatusTexts");
    }

    private static void SoulMateRow(Walk mate)
    {
        mate.Number("u32", "MateId");
        mate.Number("u16", "MateLevel");
        mate.Text("MateName");
        mate.Number("u32", "RelationshipStartDate");
        mate.Number("u32", "TotalSoulPoints");
        mate.Number("u32", "WeeklySoulPoints");
        mate.Text("PreviewStageType");
    }

    private static void SoulMatePresence(Walk presence)
    {
        presence.Number("u32", "MateId");
        presence.Text("StatusText");
        presence.Text("AuxText");
        presence.Number("u8", "IsOnline");
    }

    private static void SoulMateUpdate(Walk update)
    {
        update.Into("MateInfo", SoulMateRow);
        update.Text("StatusText");
        update.Number("u8", "UpdateKind");
    }

    private static void SoulMateBonusSetting(Walk setting)
    {
        setting.Number("u8", "Slot");
        setting.Number("u8", "Exp");
        setting.Number("u8", "Gold");
        setting.Number("u32", "TargetCharacterId");
        setting.Number("u8", "Notice");
    }

    // A guild: its id, name, notice and master, then its groups and its members, which have
    // no id of their own.
    private static void GuildRecord(Walk guild)
    {
        guild.Number("u32", "GuildId");
        guild.Text("Name");
        guild.Text("Notice");
        guild.Number("u32", "MasterCharacterId");
        guild.CountedEach("Groups", group =>
        {
            group.Number("u32", "GroupId");
            group.Text("Name");
            group.Number("u8", "Rights");
        });
        guild.CountedEach("Members", member =>
        {
            member.Number("u32", "CharacterId");
            member.Number("u32", "GroupId");
            member.Text("Name");
            member.Number("u32", "Level");
        });
    }

    // The members online: a list of their ids, then a list of where each one is.
    private static void MembersOnline(Walk online)
    {
        online.CountedColumn("u32", "Members", "CharacterId");
        online.CountedEach("Members", member => member.Text("Location"));
    }

    // The constructor's parameters, in order, with the values of the properties they set.
    private static List<(string Name, object? Value)> Positional(object decoded)
    {
        var type = decoded.GetType();
        var constructor = type.GetConstructors().MaxBy(candidate => candidate.GetParameters().Length)
            ?? throw new InvalidOperationException($"{type.Name} has no public constructor");

        return
        [
            .. constructor.GetParameters().Select(parameter =>
            {
                var property = type.GetProperty(parameter.Name!)
                    ?? throw new InvalidOperationException($"{type.Name} has no property for parameter '{parameter.Name}'");
                return (property.Name, property.GetValue(decoded));
            }),
        ];
    }

    private static bool IsList(string type) => type.Contains("list", StringComparison.Ordinal);

    private static IEnumerable<object?> Elements(object? value) =>
        value is IEnumerable elements ? elements.Cast<object?>() : throw new InvalidOperationException("expected a list");

    private static ulong AsNumber(object? value) => value switch
    {
        bool flag => flag ? 1ul : 0ul,
        GameDateTime time => time.Packed,
        int signed => unchecked((uint)signed),
        float single => BitConverter.SingleToUInt32Bits(single),
        Enum member => Convert.ToUInt64(member, CultureInfo.InvariantCulture),
        _ => Convert.ToUInt64(value, CultureInfo.InvariantCulture),
    };

    private static void Expect<T>(string where, T declared, T decoded, List<string> failures)
    {
        if (!EqualityComparer<T>.Default.Equals(declared, decoded))
        {
            failures.Add($"{where} is not what the layout puts there");
        }
    }

    private static void Expect(string where, ulong[] declared, ulong[] decoded, List<string> failures)
    {
        if (!declared.SequenceEqual(decoded))
        {
            failures.Add($"{where} is not what the layout puts there");
        }
    }

    /// <summary>
    /// Reads an object by a client layout, part by part, comparing each part with the
    /// decoded object's property of the name it is read for.
    /// </summary>
    private sealed class Walk(
        Cursor cursor,
        object decoded,
        string path,
        IReadOnlyDictionary<uint, ClassSpec> classes,
        List<string> failures)
    {
        // Reads a number and compares it with the property; gives back what was read.
        public ulong Number(string type, string property)
        {
            var read = cursor.Number(type);
            Expect($"{path}.{property}", read, AsNumber(Property(property)), failures);
            return read;
        }

        // Reads a number the decoded object keeps no property for, such as a mask or a flag.
        public ulong Unpaired(string type) => cursor.Number(type);

        // The start of an envelope that is neither compressed nor scrambled: its size, its
        // signature and flags, and a checksum. What it holds follows as it is.
        public void EnterEnvelope()
        {
            var size = cursor.UInt32();
            if (size != cursor.Remaining || cursor.Number("u8") != 'S' || cursor.Number("u8") != 0)
            {
                failures.Add($"{path}: the layout has a plain envelope to the end here");
            }

            cursor.UInt32();
        }

        // A flag with zero for true and one for false.
        public void InvertedFlag(string property) =>
            Expect($"{path}.{property}", cursor.Number("u8"), Property(property) is true ? 0ul : 1ul, failures);

        public void Text(string property) => Expect($"{path}.{property}", cursor.Utf16String(), Property(property) as string, failures);

        // An object with an id of its own, read by its own class's layout.
        public void Object(string property) =>
            CompareObject(cursor, Property(property) ?? Missing(property), classes, $"{path}.{property}", failures);

        // A part the layout says is not on the wire, so the decoded object must not have it.
        public void Absent(string property)
        {
            if (Property(property) is not null)
            {
                failures.Add($"{path}.{property} is decoded where the layout puts nothing");
            }
        }

        // A missing value occupies the same space, filled with one repeated byte.
        public bool Present(string property, int size, byte fill)
        {
            var present = !cursor.SkipIfFilled(size, fill);
            Expect($"{path}.{property} presence", present, Property(property) is not null, failures);
            return present;
        }

        // Parts that belong to an object the decoded record holds as a property.
        public void Into(string property, Action<Walk> parts) =>
            parts(new Walk(cursor, Property(property) ?? Missing(property), $"{path}.{property}", classes, failures));

        // Objects with ids of their own, behind a 32-bit count, each read by its own class's layout.
        public void Objects(string property)
        {
            var count = cursor.UInt32();
            var elements = Elements(Property(property)).ToArray();
            if (elements.Length != count)
            {
                failures.Add($"{path}.{property}: the layout has {count} objects, the codec {elements.Length}");
                return;
            }

            for (var index = 0; index < elements.Length; index++)
            {
                CompareObject(cursor, elements[index]!, classes, $"{path}.{property}[{index}]", failures);
            }
        }

        // A fixed number of numbers, each paired with the property's elements in order.
        public void Numbers(string type, string property, int count)
        {
            var read = Enumerable.Range(0, count).Select(_ => cursor.Number(type)).ToArray();
            Expect($"{path}.{property}", read, Elements(Property(property)).Select(AsNumber).ToArray(), failures);
        }

        // Numbers behind a 32-bit count, each paired with the property's elements in order.
        public void CountedNumbers(string type, string property) => Numbers(type, property, (int)cursor.UInt32());

        public void CountedTexts(string property)
        {
            var count = (int)cursor.UInt32();
            var read = Enumerable.Range(0, count).Select(_ => cursor.Utf16String()).ToArray();
            if (!read.SequenceEqual(Elements(Property(property)).Cast<string>(), StringComparer.Ordinal))
            {
                failures.Add($"{path}.{property} is not what the layout puts there");
            }
        }

        // One part of every element of a list, behind a 32-bit count: the wire carries the
        // list as one run of numbers for each part, each paired with that part of the
        // property's elements in order.
        public void CountedColumn(string type, string property, string part)
        {
            var read = Enumerable.Range(0, (int)cursor.UInt32()).Select(_ => cursor.Number(type)).ToArray();
            var decodedParts = Elements(Property(property))
                .Select(element => AsNumber(element!.GetType().GetProperty(part)?.GetValue(element)
                    ?? throw new InvalidOperationException($"{path}.{property} has no part '{part}'")))
                .ToArray();
            Expect($"{path}.{property}.{part}", read, decodedParts, failures);
        }

        // Elements with no id of their own behind a 32-bit count, each paired with the property's elements in order.
        public void CountedEach(string property, Action<Walk> parts) => Each(property, (int)cursor.UInt32(), parts);

        // A fixed number of elements, each paired with the property's elements in order.
        public void Each(string property, int count, Action<Walk> parts)
        {
            var elements = Elements(Property(property)).ToArray();
            if (elements.Length != count)
            {
                failures.Add($"{path}.{property}: the layout has {count} elements, the codec {elements.Length}");
                return;
            }

            for (var index = 0; index < count; index++)
            {
                parts(new Walk(cursor, elements[index]!, $"{path}.{property}[{index}]", classes, failures));
            }
        }

        // The id leading an object of the named class.
        public void ClassId(string wireName)
        {
            if (classes.GetValueOrDefault(cursor.UInt32())?.WireName != wireName)
            {
                failures.Add($"{path}: expected {wireName} here");
            }
        }

        public void Fail(string what) => failures.Add($"{path} {what}");

        private object? Property(string name) =>
            (decoded.GetType().GetProperty(name)
             ?? throw new InvalidOperationException($"{path}: {decoded.GetType().Name} has no property '{name}'")).GetValue(decoded);

        private object Missing(string property) =>
            throw new InvalidOperationException($"{path}.{property} is null where the layout puts an object");
    }

    private sealed class Cursor(byte[] body)
    {
        public int Offset { get; private set; }

        public int Remaining => body.Length - Offset;

        public uint UInt32() => (uint)Number("u32");

        public bool SkipIfFilled(int size, byte fill)
        {
            if (body.AsSpan(Offset, size).ContainsAnyExcept(fill))
            {
                return false;
            }

            Offset += size;
            return true;
        }

        public ulong Number(string type)
        {
            var width = type switch
            {
                "u8" => 1,
                "u16" => 2,
                "u32" or "i32" or "f32" => 4,
                "u64" => 8,
                _ => throw new InvalidOperationException($"'{type}' is not read here yet"),
            };

            var bytes = Take(width);
            return width switch
            {
                1 => bytes[0],
                2 => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
                4 => BinaryPrimitives.ReadUInt32LittleEndian(bytes),
                _ => BinaryPrimitives.ReadUInt64LittleEndian(bytes),
            };
        }

        public string Utf16String() => Encoding.Unicode.GetString(Take((int)UInt32() * sizeof(char)));

        // A list's count: its own prefix, or the computed field before it.
        public uint Count(string type, uint? computed) =>
            type.EndsWith("_u32", StringComparison.Ordinal)
                ? UInt32()
                : computed ?? throw new InvalidOperationException($"a '{type}' needs a computed count before it");

        private ReadOnlySpan<byte> Take(int length)
        {
            var bytes = body.AsSpan(Offset, length);
            Offset += length;
            return bytes;
        }
    }
}
