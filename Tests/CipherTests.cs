// Tests for the cipher core: historical test vectors for the M3/M4 models,
// stepping (double step, two-notch wheels), the plugboard, text normalisation,
// the daily key schedule and reading ciphertext kept by older saves.
using System;
using System.Linq;
using System.Reflection;
using EnigmaMod;

internal static class CipherTests
{
    public static void Run()
    {
        KnownVectors();
        Stepping();
        M4Compatibility();
        MachineProperties();
        Plugboard();
        NonLetters();
        Preprocessing();
        DailySchedule();
        StoredCiphertextFromOlderReleases();
        GoldenCiphertextFromOlderReleases();
        WireNormalizationAndStoredKey();
    }

    private static string Run(EnigmaKey key, string positions, string text)
    {
        return EnigmaCipherEngine.Process(text, EnigmaCipherEngine.CreateState(key, positions));
    }

    private static string Letters(string groups)
    {
        return new string(groups.Where(c => c >= 'A' && c <= 'Z').ToArray());
    }

    private static EnigmaKey M3(string r1, string r2, string r3, string rings, string plugboard = "")
    {
        return new EnigmaKey { Rotors = new[] { r1, r2, r3 }, Reflector = "B", RingSettings = rings, Plugboard = plugboard };
    }

    private static void KnownVectors()
    {
        TestHarness.Eq("vector: I-II-III UKW B, rings AAA, AAA", Run(M3("I", "II", "III", "AAA"), "AAA", "AAAAA"), "BDZGO");
        TestHarness.Eq("vector: I-II-III UKW B, rings BBB, AAA", Run(M3("I", "II", "III", "BBB"), "AAA", "AAAAA"), "EWTYX");

        // Operation Barbarossa, 7 July 1941 (Enigma I), first part.
        var barbarossa = M3("II", "IV", "V", "BUL", "AV BS CG DL FU HZ IN KM OW RX");
        string cipher = Letters("EDPUD NRGYS ZRCXN UYTPO MRMBO FKTBZ REZKM LXLVE FGUEY SIOZV EQMIK UBPMM YLKLT TDEIS MDICA GYKUA CTCDO MOHWX MUUIA UBSTS LRNBZ SZWNR FXWFY SSXJZ VIJHI DISHP RKLKA YUPAD TXQSP INQMA TLPIF SVKDA SCTAC DPBOP VHJK");
        string plain = Letters("AUFKL XABTE ILUNG XVONX KURTI NOWAX KURTI NOWAX NORDW ESTLX SEBEZ XSEBE ZXUAF FLIEG ERSTR ASZER IQTUN GXDUB ROWKI XDUBR OWKIX OPOTS CHKAX OPOTS CHKAX UMXEI NSAQT DREIN ULLXU HRANG ETRET ENXAN GRIFF XINFX RGTX");
        TestHarness.Eq("vector: Barbarossa 1941", Run(barbarossa, "BLA", cipher), plain);

        // M4 message: thin UKW b, Beta II IV I, rings AAAV, start VJNA.
        var m4 = new EnigmaKey
        {
            ThinRotor = "Beta", ThinReflector = "B", Rotors = new[] { "II", "IV", "I" },
            RingSettings = "AAAV", Plugboard = "AT BL DF GJ HM NW OP QY RZ VX",
        };
        string m4Cipher = Letters("NCZW VUSX PNYM INHZ XMQX SFWX WLKJ AHSH NMCO CCAK UQPM KCSM HKSE INJU SBLK IOSX CKUB HMLL XCSJ USRR DVKO HULX WCCB GVLI YXEO AHXR HKKF VDRE WEZL XOBA FGYU JQUK GRTV UKAM EURB VEKS UHHV OYHA BCJW MAKL FKLM YFVN RIZR VVRT KOFD ANJM OLBG FFLE OPRG TFLV RHOW OPBE KVWM UQFM PWPA RMFH AGKX IIBG");
        string m4Plain = Run(m4, "VJNA", m4Cipher);
        TestHarness.Eq("vector: M4 message start", m4Plain.Substring(0, 24), "VONVONJLOOKSJHFFTTTEINSE");
        TestHarness.Check("vector: M4 message end", m4Plain.EndsWith("SICHTEINSNULL", StringComparison.Ordinal), m4Plain);
    }

    private static string StepSequence(EnigmaKey key, string start, int steps)
    {
        var state = EnigmaCipherEngine.CreateState(key, start);
        var seen = new string[steps];
        for (int i = 0; i < steps; i++)
        {
            state.Step();
            seen[i] = state.GetPositions();
        }
        return string.Join(" ", seen);
    }

    private static void Stepping()
    {
        var key = M3("I", "II", "III", "AAA");
        TestHarness.Eq("step: double step from ADU", StepSequence(key, "ADU", 4), "ADV AEW BFX BFY");
        TestHarness.Eq("step: left notch has no effect", StepSequence(key, "QEV", 1), "RFW");
        var eight = M3("I", "II", "VIII", "AAA");
        TestHarness.Eq("step: VIII carries at M", StepSequence(eight, "AAM", 1), "ABN");
        TestHarness.Eq("step: VIII carries at Z", StepSequence(eight, "AAZ", 1), "ABA");

        var m4 = new EnigmaKey { ThinRotor = "Gamma", ThinReflector = "C", Rotors = new[] { "VIII", "V", "VI" }, RingSettings = "QWER" };
        var state = EnigmaCipherEngine.CreateState(m4, "KDOZ");
        for (int i = 0; i < 20000; i++)
            state.Step();
        TestHarness.Eq("step: thin rotor never moves", state.GetPositions()[0], 'K');
    }

    private static string RandomText(int seed, int length)
    {
        var rng = new Random(seed);
        return new string(Enumerable.Range(0, length).Select(_ => (char)('A' + rng.Next(26))).ToArray());
    }

    private static void M4Compatibility()
    {
        string text = RandomText(1, 500);
        string[][] pairs = { new[] { "Beta", "B", "B" }, new[] { "Gamma", "C", "C" } };
        foreach (var p in pairs)
        {
            var m4 = new EnigmaKey { ThinRotor = p[0], ThinReflector = p[1], Rotors = new[] { "VI", "VII", "VIII" }, RingSettings = "AMKQ", Plugboard = "AB CD EF" };
            var m3 = new EnigmaKey { Reflector = p[2], Rotors = new[] { "VI", "VII", "VIII" }, RingSettings = "MKQ", Plugboard = "AB CD EF" };
            TestHarness.Eq("M4 " + p[0] + "/" + p[1].ToLowerInvariant() + " at A equals M3 UKW " + p[2], Run(m4, "AXYZ", text), Run(m3, "XYZ", text));
        }
    }

    private static void MachineProperties()
    {
        var key = new EnigmaKey
        {
            ThinRotor = "Gamma", ThinReflector = "C", Rotors = new[] { "VIII", "V", "VI" },
            RingSettings = "QWER", Plugboard = "AV BS CG DL FU HZ IN KM OW RX",
        };
        string text = RandomText(2, 500);
        string cipher = Run(key, "KDOZ", text);
        TestHarness.Eq("machine: reciprocal", Run(key, "KDOZ", cipher), text);
        bool selfEnciphered = false;
        for (int i = 0; i < text.Length; i++)
            selfEnciphered |= cipher[i] == text[i];
        TestHarness.Eq("machine: no letter enciphers to itself", selfEnciphered, false);
    }

    private static void Plugboard()
    {
        var state = EnigmaCipherEngine.CreateState(M3("I", "II", "III", "AAA", "AB AC"), "AAA");
        string map = "" + (char)('A' + state.PlugboardMap[0]) + (char)('A' + state.PlugboardMap[1]) + (char)('A' + state.PlugboardMap[2]);
        TestHarness.Eq("plugboard: conflicting pair rejected", map, "BAC");

        state = EnigmaCipherEngine.CreateState(M3("I", "II", "III", "AAA", "AA ZZ X1 QW"), "AAA");
        bool involution = true;
        for (int i = 0; i < 26; i++)
            involution &= state.PlugboardMap[state.PlugboardMap[i]] == i;
        TestHarness.Check("plugboard: malformed pairs leave an involution", involution);
        TestHarness.Eq("plugboard: valid pair kept", (char)('A' + state.PlugboardMap['Q' - 'A']), 'W');
    }

    private static void NonLetters()
    {
        var key = M3("I", "II", "III", "AAA");
        var state = EnigmaCipherEngine.CreateState(key, "AAA");
        TestHarness.Eq("non-letters: copied as is", EnigmaCipherEngine.Process("A Ü", state), "B Ü");
        TestHarness.Eq("non-letters: do not step the rotors", state.GetPositions(), "AAB");
        TestHarness.Eq("non-letters: spaces do not change the cipher", Run(key, "AAA", "AA AAA").Replace(" ", ""), "BDZGO");
    }

    private static void Preprocessing()
    {
        Localization.Language = "german";
        TestHarness.Eq("preprocess: umlauts and sharp s",
            MessagePreprocessor.Preprocess("Grüße aus Lübeck, Öl und Äpfel"), "GRUESSEAUSLUEBECKYOELUNDAEPFEL");
        TestHarness.Eq("preprocess: German CH and digits", MessagePreprocessor.Preprocess("Nacht 1500"), "NAQTEINZFUENFCENTA");
        Localization.Language = "english";
        TestHarness.Eq("preprocess: accents reduced, Ł left for the machine",
            MessagePreprocessor.Preprocess("Café Señor Łódź"), "CAFESENORŁODZ");
        Localization.Language = "russian";
        TestHarness.Eq("preprocess: Cyrillic transliteration", MessagePreprocessor.Preprocess("Йод Ёж"), "YODYOZH");
        Localization.Language = "english";
    }

    private static void DailySchedule()
    {
        DateTime triton = new DateTime(1942, 2, 1), gammaC = new DateTime(1943, 7, 1);
        int wrongMachine = 0, badLengths = 0, badPlugboard = 0, noNaval = 0, gammaEarly = 0, thinCEarly = 0, gammaLate = 0, thinCLate = 0;
        for (var d = new DateTime(1939, 9, 1); d <= new DateTime(1945, 5, 8); d = d.AddDays(1))
        {
            var day = DailyKey.ForDate(d.Year, d.Month, d.Day);
            var key = day.ToEnigmaKey();
            if (key.IsFourRotor != (d >= triton)) wrongMachine++;
            if (day.RingSettings.Length != key.RotorCount || day.WindowPositions.Length != key.RotorCount) badLengths++;
            string pairs = day.Plugboard.Replace(" ", "");
            if (pairs.Length != 20 || pairs.Distinct().Count() != 20) badPlugboard++;
            if (!day.Rotors.Any(r => r == "VI" || r == "VII" || r == "VIII")) noNaval++;
            if (!key.IsFourRotor) continue;
            bool early = d < gammaC;
            if (day.ThinRotor == "Gamma") { if (early) gammaEarly++; else gammaLate++; }
            if (day.ThinReflector == "C") { if (early) thinCEarly++; else thinCLate++; }
        }
        TestHarness.Eq("schedule: three rotors before 1 Feb 1942, four after", wrongMachine, 0);
        TestHarness.Eq("schedule: ring and window lengths match the machine", badLengths, 0);
        TestHarness.Eq("schedule: ten distinct plugboard pairs", badPlugboard, 0);
        TestHarness.Eq("schedule: a naval wheel every day", noNaval, 0);
        TestHarness.Eq("schedule: no Gamma before 1 July 1943", gammaEarly, 0);
        TestHarness.Eq("schedule: no thin c before 1 July 1943", thinCEarly, 0);
        TestHarness.Check("schedule: Gamma and thin c used after 1 July 1943", gammaLate > 0 && thinCLate > 0,
            "Gamma days " + gammaLate + ", thin c days " + thinCLate);
    }

    // Saves keep the ciphertext made by the release that received the message.
    // The journal must still find the key that reproduces it.
    private static void StoredCiphertextFromOlderReleases()
    {
        const BindingFlags privateStatic = BindingFlags.NonPublic | BindingFlags.Static;
        MethodInfo buildLegacy = typeof(DailyKey).GetMethod("BuildLegacyKey", privateStatic);
        MethodInfo pickMonthOrder = typeof(DailyKey).GetMethod("PickMonthOrder", privateStatic);
        const string plain = "UBOOTEKURSNORDWESTXFEINDGELEITGESIQTET";
        int total = 0, recovered = 0;
        for (var d = new DateTime(1939, 9, 1); d <= new DateTime(1945, 5, 8); d = d.AddDays(7))
        {
            var current = DailyKey.ForDate(d.Year, d.Month, d.Day);
            var unordered = (DailyKey)buildLegacy.Invoke(null, new object[] { d });
            var ordered = (DailyKey)buildLegacy.Invoke(null, new object[] { d });
            ordered.Rotors = (string[])pickMonthOrder.Invoke(null, new object[] { d, ordered.Rotors });

            foreach (var release in new[] { current, ordered, unordered })
            {
                var key = release.ToEnigmaKey();
                string id = "msg-" + d.Ticks;
                string cipher = Run(key, DailyKey.PositionsForMessage(id, key.RotorCount), plain);
                string positions;
                var found = current.KeyForStoredCiphertext(plain, id, cipher, out positions);
                total++;
                if (Run(found, positions, cipher) == plain) recovered++;
            }
        }
        TestHarness.Eq("saves: ciphertext of current and older releases decrypts", recovered, total);
    }

    private struct GoldenMessage
    {
        public readonly string Release, MessageId, Key, Positions, Ciphertext;
        public readonly DateTime Date;
        public readonly int Text;

        public GoldenMessage(string release, int year, int month, int day, string messageId, int text, string key, string positions, string ciphertext)
        {
            Release = release; Date = new DateTime(year, month, day); MessageId = messageId;
            Text = text; Key = key; Positions = positions; Ciphertext = ciphertext;
        }
    }

    // German radio texts with umlauts, ß, digits and punctuation.
    private static readonly string[] GoldenTexts =
    {
        "Feindlicher Geleitzug gesichtet, Kurs 270, Fahrt 9 Knoten. Übernehmen Sie Fühlung!",
        "An alle Boote: Wetterlage verschlechtert sich, Böen bis Stärke 8 aus Südwest.",
        "Größte Vorsicht, Zerstörer östlich Quadrat 4512. Tauchen und abwarten.",
        "Treffpunkt mit Versorger um 0400 Uhr, Rückmarsch über Lorient.",
    };

    // Ciphertext made by the released builds themselves (Gen.cs compiled with
    // git show <commit>:Source/{EnigmaCipherEngine,MessagePreprocessor,
    // PreprocessRules,DailyKeySchedule}.cs, language german). 0714129 is the first
    // daily-key release (four rotors on every date, unordered draw); 8398154 is
    // HEAD before umlauts were spelled out and Gamma/c were limited to July 1943
    // (64ad95b produced the same output). Umlauts were kept in the text and
    // stepped the rotors, so they show up in the ciphertext.
    private static readonly GoldenMessage[] Golden =
    {
            new GoldenMessage("0714129", 1940, 5, 10, "golden-0", 0, "Beta C III VI II", "QPYA", "LRYHNWNXTIHTFMQFFMXMTZSOOJZSJPDEECDIGTHGJAMJMCHYKFKSLQSZPYINGT\u00DCSDVWTPRMLOVMY\u00DCNOESL"),
            new GoldenMessage("0714129", 1941, 11, 4, "golden-1", 1, "Beta C VII I IV", "EXQG", "BKGEIOUVBWTCRJOHXKVQYTAOTNZLSIXIUVSNRTAN\u00D6PXXBBDM\u00C4CLXVVAQKKUK\u00DCBBSLLH"),
            new GoldenMessage("0714129", 1942, 2, 3, "golden-2", 2, "Gamma C IV VIII III", "RFIM", "NK\u00D6ZWJCEVMHHJELMUNNL\u00D6ZCF\u00D6EVDFVJHGZYSIBHBADIXPBXMVPESCVSDFNPDTZOZNGJHXFYQ"),
            new GoldenMessage("0714129", 1942, 3, 15, "golden-3", 3, "Gamma B VIII VI V", "FMAR", "VBGYHNERPDHKNEZLADKIPNVNBQRJJQRXYPRVVCRJSZ\u00DCKODWAVR\u00DCJZUDQXZMBGN"),
            new GoldenMessage("0714129", 1942, 9, 1, "golden-4", 0, "Gamma B I VII III", "SUTX", "VMTRJGZKGJWADDXNQFZSCVPOIVDDOCCLMYWESZZRZUITFXUCOFDLLESICBCAXN\u00DCVRFSFNLQBPPQK\u00DCBMAQF"),
            new GoldenMessage("0714129", 1942, 12, 24, "golden-5", 1, "Gamma C VII IV I", "GBLC", "RXJISZXFTMOOVPSYDSNJUHRFSMNWBJVDMNSUHGQI\u00D6SEMUPLV\u00C4FRFTUUMGBNI\u00DCQYHCNK"),
            new GoldenMessage("0714129", 1943, 2, 20, "golden-6", 2, "Gamma B V I III", "UJDI", "RN\u00D6VULKUGABZJVKMBXGS\u00D6IOU\u00D6FUKRKBCIXDBNZULUDRWBYBEMGIFMRIGYMWBICBXABFYFHMN"),
            new GoldenMessage("0714129", 1943, 6, 28, "golden-7", 3, "Gamma C VI VII III", "HRVN", "PMZMKNXQBAHUPNSOGHXVTFDBEQRKURGNHSXYFQTPDF\u00DCHONJHLE\u00DCHZSFGMGWOLE"),
            new GoldenMessage("0714129", 1943, 8, 10, "golden-8", 0, "Gamma C VI II V", "VYNT", "KSXIHIYRZYRYRSPADHLTUWEYLOKIWCWZYHKYDGCKEESTMHOSWCQPAPUFAKWWTJ\u00DCKAHZQNYMZULYX\u00DCYWKRF"),
            new GoldenMessage("0714129", 1944, 4, 1, "golden-9", 1, "Gamma B III IV VI", "IGGY", "CDOCTTXSPBLQUZUJBHYGIJABKWLOKKERXVIOXVHF\u00D6STCKCRD\u00C4ENXYPQHKJCG\u00DCGDHMZN"),
            new GoldenMessage("8398154", 1940, 5, 10, "golden-0", 0, "- C III VI II", "QPY", "KUJDGITBIBRUMVHQEGZXPFVRPIBKXYWJIKKFHXELBXWIDBIDETCEZEAGXQZZWY\u00DCQJYHDMFVHKRGZ\u00DCKDIWP"),
            new GoldenMessage("8398154", 1941, 11, 4, "golden-1", 1, "- C VII I IV", "EXQ", "ESLDJYYPCYNSTDUPVVZZWCGUYAUSMTKBGZBEYXFR\u00D6USWHQZO\u00C4BPUINCDTNAD\u00DCWHRKGG"),
            new GoldenMessage("8398154", 1942, 2, 3, "golden-2", 2, "Gamma C IV VIII III", "RFIM", "NK\u00D6ZWJCEVMHHJELMUNNL\u00D6ZCF\u00D6EVDFVJHGZYSIBHBADIXPBXMVPESCVSDFNPDTZOZNGJHXFYQ"),
            new GoldenMessage("8398154", 1942, 3, 15, "golden-3", 3, "Gamma B VIII VI V", "FMAR", "VBGYHNERPDHKNEZLADKIPNVNBQRJJQRXYPRVVCRJSZ\u00DCKODWAVR\u00DCJZUDQXZMBGN"),
            new GoldenMessage("8398154", 1942, 9, 1, "golden-4", 0, "Gamma B I VII III", "SUTX", "VMTRJGZKGJWADDXNQFZSCVPOIVDDOCCLMYWESZZRZUITFXUCOFDLLESICBCAXN\u00DCVRFSFNLQBPPQK\u00DCBMAQF"),
            new GoldenMessage("8398154", 1942, 12, 24, "golden-5", 1, "Gamma C VII IV I", "GBLC", "RXJISZXFTMOOVPSYDSNJUHRFSMNWBJVDMNSUHGQI\u00D6SEMUPLV\u00C4FRFTUUMGBNI\u00DCQYHCNK"),
            new GoldenMessage("8398154", 1943, 2, 20, "golden-6", 2, "Gamma B V VIII II", "UJDI", "KQ\u00D6AGGJURBTMJUJEZBAA\u00D6LTE\u00D6YCJOHPKENSNECNFTPSNIJPKDYQSDZCFFZWKKSKFUGMBXIOZ"),
            new GoldenMessage("8398154", 1943, 6, 28, "golden-7", 3, "Gamma C VI VII III", "HRVN", "PMZMKNXQBAHUPNSOGHXVTFDBEQRKURGNHSXYFQTPDF\u00DCHONJHLE\u00DCHZSFGMGWOLE"),
            new GoldenMessage("8398154", 1943, 8, 10, "golden-8", 0, "Gamma C VI II V", "VYNT", "KSXIHIYRZYRYRSPADHLTUWEYLOKIWCWZYHKYDGCKEESTMHOSWCQPAPUFAKWWTJ\u00DCKAHZQNYMZULYX\u00DCYWKRF"),
            new GoldenMessage("8398154", 1944, 4, 1, "golden-9", 1, "Gamma B III IV VI", "IGGY", "CDOCTTXSPBLQUZUJBHYGIJABKWLOKKERXVIOXVHF\u00D6STCKCRD\u00C4ENXYPQHKJCG\u00DCGDHMZN"),
    };

    private static string KeyName(EnigmaKey key)
    {
        return (key.ThinRotor ?? "-") + " " + (key.ThinReflector ?? key.Reflector) + " " + string.Join(" ", key.Rotors);
    }

    private static void GoldenCiphertextFromOlderReleases()
    {
        Localization.Language = "german";
        int found = 0, legacyDecrypts = 0, currentFound = 0;
        foreach (var g in Golden)
        {
            var day = DailyKey.ForDate(g.Date.Year, g.Date.Month, g.Date.Day);
            string text = GoldenTexts[g.Text];
            string positions;
            var key = day.KeyForStoredCiphertext(text, g.MessageId, g.Ciphertext, out positions);
            string label = g.Release + " " + g.Date.ToString("yyyy-MM-dd");
            bool same = KeyName(key) == g.Key && positions == g.Positions;
            TestHarness.Check("golden " + label + ": key " + g.Key + " " + g.Positions + " recovered", same,
                "got " + KeyName(key) + " " + positions);
            if (same) found++;

            string decrypted = EnigmaCipherEngine.ProcessLegacy(g.Ciphertext, EnigmaCipherEngine.CreateState(key, positions));
            if (decrypted == MessagePreprocessor.PreprocessLegacy(text)) legacyDecrypts++;

            // A message received with this release's rules resolves to today's key.
            var today = day.ToEnigmaKey();
            string todayPositions = DailyKey.PositionsForMessage(g.MessageId, today.RotorCount);
            string fresh = EnigmaCipherEngine.Process(MessagePreprocessor.Preprocess(text), EnigmaCipherEngine.CreateState(today, todayPositions));
            string freshPositions;
            var freshKey = day.KeyForStoredCiphertext(text, g.MessageId, fresh, out freshPositions);
            if (KeyName(freshKey) == KeyName(today) && freshPositions == todayPositions) currentFound++;
        }
        TestHarness.Eq("golden: keys recovered", found, Golden.Length);
        TestHarness.Eq("golden: old ciphertext decrypts to the old text", legacyDecrypts, Golden.Length);
        TestHarness.Eq("golden: current ciphertext resolves to today's key", currentFound, Golden.Length);
        Localization.Language = "english";
    }

    private static void WireNormalizationAndStoredKey()
    {
        Localization.Language = "english";
        string source = "L\u00F8rdag \u00C6r\u00F8 \u0141\u00F3d\u017A";
        string wire = MessagePreprocessor.PreprocessForWire(source);
        TestHarness.Eq("wire: Nordic and Polish letters fold to A-Z", wire, "LOERDAGAEROELODZ");

        var day = DailyKey.ForDate(1942, 6, 15);
        var key = day.ToEnigmaKey();
        string id = "wire-nordic-1";
        string expectedPos = DailyKey.PositionsForMessage(id, key.RotorCount);
        string cipher = Run(key, expectedPos, wire);
        string resolvedPos;
        var resolvedKey = day.KeyForStoredCiphertext(source, id, cipher, out resolvedPos);
        TestHarness.Eq("wire: stored key recovers wire ciphertext", Run(resolvedKey, resolvedPos, cipher), wire);
        TestHarness.Eq("wire: resolved positions match", resolvedPos, expectedPos);
    }
}
