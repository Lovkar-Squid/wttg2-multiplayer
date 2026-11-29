using System;
using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Cheats;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class CheatTests
    {
        static T RoundTrip<T>(T msg) where T : class, IMessage
        {
            MsgType type;
            IMessage back = Codec.Decode(Codec.Encode(msg), out type);
            Assert.Equal(msg.Type, type);
            return Assert.IsType<T>(back);
        }

        static CheatContext Open()
        {
            return new CheatContext
            {
                Enabled = true,
                Live = true,
                MutexIdle = true,
                PowerOn = true,
                ThreatsActive = true,
            };
        }

        // ---------------------------------------------------------------- settings and messages

        [Fact]
        public void Welcome_carries_the_cheat_switch()
        {
            WelcomeMsg back = RoundTrip(new WelcomeMsg { HostName = "h", Anomalies = new AnomalySettings { Variant = OperatorVariant.Anomalies }, Cheats = true });
            Assert.True(back.Cheats);
            Assert.True(back.Anomalies.On);
            Assert.False(RoundTrip(new WelcomeMsg { HostName = "h" }).Cheats);
        }

        [Fact]
        public void Welcome_from_a_protocol_1_5_host_means_no_cheats()
        {
            byte[] payload = Codec.Encode(new WelcomeMsg { HostName = "h", Cheats = true });
            var old = new byte[payload.Length - 1 - DirectorTail()]; // a 1.5 host ends after the settings block
            Array.Copy(payload, old, old.Length);
            MsgType t;
            var w = Assert.IsType<WelcomeMsg>(Codec.Decode(old, out t));
            Assert.False(w.Cheats);
            Assert.NotNull(w.Anomalies);
        }

        [Fact]
        public void A_protocol_1_5_reader_skips_the_cheat_switch()
        {
            // the old reader stops after the settings block; the codec ignores trailing bytes
            byte[] payload = Codec.Encode(new WelcomeMsg { HostName = "h", Cheats = true });
            using (var ms = new MemoryStream(payload, 1, payload.Length - 1))
            using (var r = new BinaryReader(ms))
            {
                var w = new WelcomeMsg();
                r.ReadUInt32();
                r.ReadString();
                r.ReadByte();
                r.ReadByte();
                r.ReadString();
                r.ReadString();
                r.ReadBoolean();
                r.ReadByte();
                r.ReadBoolean();
                new AnomalySettings().Read(r);
                Assert.Equal(1 + DirectorTail(), ms.Length - ms.Position); // the cheat switch, then the 1.9 director and 1.12 versus settings
                GC.KeepAlive(w);
            }
        }

        /// <summary>The bytes of the director settings that protocol 1.9 appends after the cheat switch.</summary>
        /// <summary>What follows the cheat switch in Welcome: the 1.9 director settings and the 1.12 versus settings.</summary>
        static int DirectorTail()
        {
            var ms = new MemoryStream();
            new Director.DirectorSettings().Write(new BinaryWriter(ms));
            new Versus.VersusSettings().Write(new BinaryWriter(ms));
            return (int)ms.Length;
        }

        [Fact]
        public void Cheat_messages_round_trip()
        {
            CheatStateMsg st = RoundTrip(new CheatStateMsg { Enabled = true, NoThreats = true });
            Assert.True(st.Enabled);
            Assert.True(st.NoThreats);

            CheatRequestMsg rq = RoundTrip(new CheatRequestMsg { Id = 77, Cheat = CheatId.AddCoins, Amount = 1000 });
            Assert.Equal(77, rq.Id);
            Assert.Equal(CheatId.AddCoins, rq.Cheat);
            Assert.Equal(1000, rq.Amount);

            CheatResultMsg rs = RoundTrip(new CheatResultMsg { Id = 77, Cheat = CheatId.Cult, Reason = CheatReason.EnemyActive, Detail = "x" });
            Assert.False(rs.Accepted);
            Assert.Equal(CheatReason.EnemyActive, rs.Reason);
            Assert.Equal("x", rs.Detail);

            CheatEventMsg ev = RoundTrip(new CheatEventMsg { Cheat = CheatId.AddCoins, Amount = 500, By = CheatUser.Operator });
            Assert.Equal("Cheat: +500 DOS coins by the Operator", ev.Line);
        }

        [Fact]
        public void Long_cheat_details_are_cut()
        {
            CheatResultMsg rs = RoundTrip(new CheatResultMsg { Detail = new string('a', 500) });
            Assert.Equal(160, rs.Detail.Length);
            CheatEventMsg ev = RoundTrip(new CheatEventMsg { Detail = new string('b', 500) });
            Assert.Equal(160, ev.Detail.Length);
        }

        [Fact]
        public void A_bad_cheat_state_version_is_a_protocol_error()
        {
            byte[] payload = Codec.Encode(new CheatStateMsg());
            payload[1] = 0;
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(payload, out t));
        }

        [Fact]
        public void Cheat_message_types_are_in_their_range()
        {
            foreach (MsgType m in new[] { MsgType.CheatState, MsgType.CheatResult, MsgType.CheatEvent, MsgType.CheatRequest })
                Assert.InRange((byte)m, 0xB0, 0xBF);
            Assert.True(ProtocolInfo.ProtoMinor >= 6); // 1.6 added the cheats; later minors keep them
        }

        [Fact]
        public void Lobby_announces_the_cheat_switch()
        {
            var data = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> kv in LobbyMetadata.Make("0.9.3", "b", ModeId.Operator, "h", null, true)) data[kv.Key] = kv.Value;
            Func<string, string> get = k => data.ContainsKey(k) ? data[k] : "";
            Assert.Equal("1", data[LobbyMetadata.KeyCheats]);
            LobbyCheck c = LobbyMetadata.Check(get, "0.9.3", "b", ModeId.Operator);
            Assert.True(c.Ok);
            Assert.True(c.Cheats);

            data[LobbyMetadata.KeyCheats] = "0";
            Assert.False(LobbyMetadata.Check(get, "0.9.3", "b", ModeId.Operator).Cheats);
            data.Remove(LobbyMetadata.KeyCheats); // an older host
            Assert.False(LobbyMetadata.Check(get, "0.9.3", "b", ModeId.Operator).Cheats);
            Assert.False(LobbyMetadata.ReadCheats(get));
        }

        [Fact]
        public void The_old_lobby_overload_announces_no_cheats()
        {
            foreach (KeyValuePair<string, string> kv in LobbyMetadata.Make("0.9.3", "b", ModeId.GhostTest, "h"))
                if (kv.Key == LobbyMetadata.KeyCheats) Assert.Equal("0", kv.Value);
        }

        // ---------------------------------------------------------------- the table

        [Fact]
        public void Every_cheat_id_has_one_entry_with_a_label_and_help()
        {
            var seen = new HashSet<CheatId>();
            foreach (CheatDef d in CheatTable.All)
            {
                Assert.True(seen.Add(d.Id), d.Id + " twice");
                Assert.False(string.IsNullOrEmpty(d.Label));
                Assert.False(string.IsNullOrEmpty(d.Help));
                Assert.True(d.Cooldown > 0, d.Id + " has no cooldown");
                Assert.True(d.MinAmount <= d.MaxAmount);
                Assert.DoesNotContain("unknown", CheatText.What(d.Id, Math.Max(d.MinAmount, 1)));
            }
            foreach (CheatId id in Enum.GetValues(typeof(CheatId)))
                if (id != CheatId.None) Assert.True(CheatTable.Known(id), id + " has no table entry");
            Assert.False(CheatTable.Known(CheatId.None));
            Assert.Null(CheatTable.Get((CheatId)250));
        }

        [Fact]
        public void Threat_cheats_need_an_idle_mutex_and_anomaly_cheats_the_variant()
        {
            foreach (CheatId id in new[] { CheatId.Hitman, CheatId.Cult, CheatId.Blackout, CheatId.DollMaker })
                Assert.True((CheatTable.Get(id).Gates & CheatGate.MutexIdle) != 0, id.ToString());
            foreach (CheatId id in new[] { CheatId.SpawnAnomaly, CheatId.ClearAnomalies })
                Assert.Equal(CheatGroup.Anomalies, CheatTable.Get(id).Group);
            Assert.True((CheatTable.Get(CheatId.SpawnAnomaly).Gates & CheatGate.Anomalies) != 0);
        }

        [Fact]
        public void Free_items_are_a_fixed_list()
        {
            Assert.NotEmpty(CheatTable.Items);
            var seen = new HashSet<int>();
            foreach (CheatItem i in CheatTable.Items)
            {
                Assert.True(seen.Add(i.Product));
                Assert.True(CheatTable.IsItem(i.Product));
                Assert.Equal(i.Name, CheatTable.ItemName(i.Product));
            }
            Assert.True(CheatTable.IsItem(0)); // the wifi dongle level 2 is the game's product 0
            Assert.False(CheatTable.IsItem(5));
            Assert.False(CheatTable.IsItem(-1));
            Assert.False(CheatTable.IsItem(9999));
        }

        // ---------------------------------------------------------------- the log text

        [Fact]
        public void Log_lines_name_the_cheat_and_the_player()
        {
            Assert.Equal("Cheat: +500 DOS coins by the Operator", CheatText.Line(CheatId.AddCoins, 500, CheatUser.Operator, null));
            Assert.Equal("Cheat: -1,000 DOS coins by the hacker", CheatText.Line(CheatId.RemoveCoins, 1000, CheatUser.Hacker, ""));
            Assert.Equal("Cheat: the clock skipped 1 h by the player", CheatText.Line(CheatId.SkipTime, 60, CheatUser.Player, null));
            Assert.Equal("Cheat: the clock skipped 10 min by the guest", CheatText.Line(CheatId.SkipTime, 10, CheatUser.Guest, null));
            Assert.Equal("Cheat: a blackout by the hacker (power OFF)", CheatText.Line(CheatId.Blackout, 0, CheatUser.Hacker, "power OFF"));
            Assert.Equal("Cheat: a free " + CheatTable.Items[0].Name + " by the Operator", CheatText.Line(CheatId.FreeItem, CheatTable.Items[0].Product, CheatUser.Operator, null));
            Assert.Contains("ON", CheatText.What(CheatId.NoThreats, 1));
            Assert.Contains("OFF", CheatText.What(CheatId.NoThreats, 0));
            Assert.Equal("2 h", CheatText.Minutes(120));
            Assert.Equal("90 min", CheatText.Minutes(90));
        }

        [Fact]
        public void Refusals_read_as_one_line()
        {
            Assert.Equal("Hitman (Lucas): not while a threat is running", CheatValidator.Refusal(CheatId.Hitman, CheatReason.EnemyActive, null));
            Assert.Equal("Add coins: cooling down (1 s)", CheatValidator.Refusal(CheatId.AddCoins, CheatReason.Cooldown, "1 s"));
            foreach (CheatReason r in Enum.GetValues(typeof(CheatReason)))
                Assert.NotEqual("refused", CheatValidator.Describe(r));
        }

        [Fact]
        public void History_keeps_the_last_lines()
        {
            var h = new CheatHistory();
            for (int i = 0; i < CheatHistory.Max + 5; i++) h.Add("line " + i);
            h.Add(null);
            Assert.Equal(CheatHistory.Max, h.Lines.Count);
            Assert.Equal("line 5", h.Lines[0]);
            Assert.Equal(CheatHistory.Max + 5, h.Added);
            h.Add(new string('x', 300));
            Assert.Equal(200, h.Lines[h.Lines.Count - 1].Length);
        }

        // ---------------------------------------------------------------- validation

        [Fact]
        public void Validation_order_known_enabled_live_paused_night()
        {
            var v = new CheatValidator();
            Assert.Equal(CheatReason.UnknownCheat, v.Validate(CheatId.None, 0, Open(), 0).Reason);
            Assert.Equal(CheatReason.UnknownCheat, v.Validate((CheatId)99, 0, Open(), 0).Reason);
            CheatContext c = Open();
            c.Enabled = false;
            c.Live = false;
            Assert.Equal(CheatReason.CheatsOff, v.Validate(CheatId.AddCoins, 10, c, 0).Reason);
            c.Enabled = true;
            Assert.Equal(CheatReason.NotLive, v.Validate(CheatId.AddCoins, 10, c, 0).Reason);
            c.Live = true;
            c.Paused = true;
            Assert.Equal(CheatReason.Paused, v.Validate(CheatId.AddCoins, 10, c, 0).Reason);
            c.Paused = false;
            c.NightOver = true;
            Assert.Equal(CheatReason.NightOver, v.Validate(CheatId.AddCoins, 10, c, 0).Reason);
            Assert.True(v.Validate(CheatId.AddCoins, 10, Open(), 0).Accepted);
        }

        [Fact]
        public void Amounts_are_checked()
        {
            var v = new CheatValidator();
            Assert.Equal(CheatReason.BadAmount, v.Validate(CheatId.AddCoins, 0, Open(), 0).Reason);
            Assert.Equal(CheatReason.BadAmount, v.Validate(CheatId.AddCoins, -5, Open(), 0).Reason);
            Assert.Equal(CheatReason.BadAmount, v.Validate(CheatId.AddCoins, CheatTable.MaxCoins + 1, Open(), 0).Reason);
            Assert.True(v.Validate(CheatId.AddCoins, CheatTable.MaxCoins, Open(), 0).Accepted);
            Assert.Equal(CheatReason.BadAmount, v.Validate(CheatId.SkipTime, 0, Open(), 0).Reason);
            Assert.Equal(CheatReason.BadAmount, v.Validate(CheatId.SkipTime, CheatTable.MaxSkipMinutes + 1, Open(), 0).Reason);
            Assert.True(v.Validate(CheatId.SkipTime, 60, Open(), 0).Accepted);
            Assert.Equal(CheatReason.BadAmount, v.Validate(CheatId.Hitman, 3, Open(), 0).Reason);
            Assert.Equal(CheatReason.BadAmount, v.Validate(CheatId.FreeItem, 9999, Open(), 0).Reason);
            Assert.Equal(CheatReason.BadAmount, v.Validate(CheatId.FreeItem, 6, Open(), 0).Reason);
            Assert.True(v.Validate(CheatId.FreeItem, CheatTable.Items[0].Product, Open(), 0).Accepted);
            Assert.Equal(CheatReason.BadAmount, v.Validate(CheatId.NoThreats, 2, Open(), 0).Reason);
        }

        [Fact]
        public void The_cooldown_is_per_cheat_and_shared()
        {
            var v = new CheatValidator();
            Assert.True(v.Validate(CheatId.Hitman, 0, Open(), 100).Accepted);
            v.Commit(CheatId.Hitman, 100);
            CheatVerdict r = v.Validate(CheatId.Hitman, 0, Open(), 105);
            Assert.Equal(CheatReason.Cooldown, r.Reason);
            Assert.Equal("15 s", r.Detail);
            Assert.True(v.Validate(CheatId.AddCoins, 1, Open(), 105).Accepted);
            Assert.True(v.Validate(CheatId.Hitman, 0, Open(), 120.01).Accepted);
            v.Commit(CheatId.Hitman, 130);
            v.Reset();
            Assert.True(v.Validate(CheatId.Hitman, 0, Open(), 131).Accepted);
        }

        [Fact]
        public void Gates_follow_the_hosts_world()
        {
            var v = new CheatValidator();
            CheatContext c = Open();
            c.MutexIdle = false;
            Assert.Equal(CheatReason.EnemyActive, v.Validate(CheatId.Hitman, 0, c, 0).Reason);
            Assert.Equal(CheatReason.EnemyActive, v.Validate(CheatId.Cult, 0, c, 0).Reason);
            Assert.True(v.Validate(CheatId.AddCoins, 5, c, 0).Accepted);
            Assert.True(v.Validate(CheatId.Virus, 0, c, 0).Accepted);

            c = Open();
            c.LockedOut = true;
            Assert.Equal(CheatReason.EnemyActive, v.Validate(CheatId.Blackout, 0, c, 0).Reason);

            c = Open();
            c.PowerOn = false;
            Assert.Equal(CheatReason.PowerOff, v.Validate(CheatId.Blackout, 0, c, 0).Reason);
            Assert.Equal(CheatReason.PowerOff, v.Validate(CheatId.Cult, 0, c, 0).Reason);
            Assert.True(v.Validate(CheatId.BreakerOn, 0, c, 0).Accepted);
            Assert.Equal(CheatReason.PowerOn, v.Validate(CheatId.BreakerOn, 0, Open(), 0).Reason);

            c = Open();
            c.BeingHacked = true;
            Assert.Equal(CheatReason.BeingHacked, v.Validate(CheatId.HackAttack, 0, c, 0).Reason);
            Assert.Equal(CheatReason.BeingHacked, v.Validate(CheatId.Blackout, 0, c, 0).Reason);

            c = Open();
            c.ThreatsActive = false;
            Assert.Equal(CheatReason.ThreatsNotActive, v.Validate(CheatId.PoliceTrace, 0, c, 0).Reason);
            Assert.Equal(CheatReason.ThreatsNotActive, v.Validate(CheatId.Blackout, 0, c, 0).Reason);
            c.PowerOn = false;
            Assert.True(v.Validate(CheatId.BreakerOn, 0, c, 0).Accepted); // the breaker is the player's own click
            c.PowerOn = true;
            Assert.Equal(CheatReason.ThreatsNotActive, v.Validate(CheatId.Breather, 0, c, 0).Reason);
            Assert.True(v.Validate(CheatId.Hitman, 0, c, 0).Accepted);
            Assert.True(v.Validate(CheatId.DollMaker, 0, c, 0).Accepted); // releasing him begins the threats

            c = Open();
            c.BeingHacked = true;
            Assert.Equal(CheatReason.BeingHacked, v.Validate(CheatId.Hitman, 0, c, 0).Reason);

            Assert.Equal(CheatReason.AnomaliesOff, v.Validate(CheatId.SpawnAnomaly, 0, Open(), 0).Reason);
            Assert.Equal(CheatReason.AnomaliesOff, v.Validate(CheatId.ClearAnomalies, 0, Open(), 0).Reason);
            c = Open();
            c.AnomaliesOn = true;
            Assert.True(v.Validate(CheatId.SpawnAnomaly, 0, c, 0).Accepted);
        }

        [Fact]
        public void No_threats_switches_only_to_the_other_state()
        {
            var v = new CheatValidator();
            Assert.True(v.Validate(CheatId.NoThreats, 1, Open(), 0).Accepted);
            Assert.Equal(CheatReason.AlreadyDone, v.Validate(CheatId.NoThreats, 0, Open(), 0).Reason);
            CheatContext c = Open();
            c.NoThreatsOn = true;
            Assert.True(v.Validate(CheatId.NoThreats, 0, c, 0).Accepted);
            Assert.Equal(CheatReason.AlreadyDone, v.Validate(CheatId.NoThreats, 1, c, 0).Reason);
        }

        // ---------------------------------------------------------------- the guest's tracker

        [Fact]
        public void Tracker_matches_answers_and_expires_lost_requests()
        {
            var t = new CheatTracker { Timeout = 5 };
            CheatRequestMsg a = t.Create(CheatId.AddCoins, 100, 0);
            CheatRequestMsg b = t.Create(CheatId.Hitman, 0, 1);
            Assert.NotEqual(a.Id, b.Id);
            Assert.True(t.IsOpen(CheatId.Hitman));
            Assert.Same(a, t.Match(new CheatResultMsg { Id = a.Id }));
            Assert.Null(t.Match(new CheatResultMsg { Id = a.Id }));
            Assert.Null(t.Match(null));
            Assert.Empty(t.Expire(5.5));
            List<CheatRequestMsg> gone = t.Expire(6.5);
            Assert.Single(gone);
            Assert.Same(b, gone[0]);
            Assert.Equal(0, t.OpenCount);
            Assert.False(t.IsOpen(CheatId.Hitman));
        }

        [Fact]
        public void Tracker_ids_skip_zero_when_they_wrap()
        {
            var t = new CheatTracker();
            ushort last = 0;
            for (int i = 0; i < 70000; i++)
            {
                CheatRequestMsg r = t.Create(CheatId.AddCoins, 1, 0);
                Assert.NotEqual(0, r.Id);
                last = r.Id;
                t.Match(new CheatResultMsg { Id = r.Id });
            }
            Assert.NotEqual(0, last);
        }
    }
}
