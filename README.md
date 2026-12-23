# Guerrila-Warfare
# Guerilla Warfare — Ages of Conflict: World War Simulator

![Guerilla Warfare](logo.png)

**v1.2.0**

Mod BepInEx (HarmonyX) yang menambahkan mekanik **perang gerilya**: setiap wilayah yang
diduduki (occupation) memicu perlawanan partisan dari negara yang sah. Perlawanan itu
tumbuh makin kuat, melakukan serangan raid, melemahkan pendudukan, dan pada akhirnya
memaksa penjajah menarik pasukan, membuat perdamaian, dan membebaskan wilayah yang diduduki.

Berlaku simetris: saat pemain menyerang AI, rakyat AI menjadi gerilyawan; saat AI menyerang
pemain, pemain otomatis mendapat pertahanan gerilya yang sama. Tidak ada perbedaan antara
"partisan pemain" dan "partisan AI".

## Yang Baru di v1.2.0

- **Country Events**: setiap kejadian penting muncul sebagai popup teks di peta dan
  tercatat di **World Chronicle** dengan ikon sendiri (perlawanan bangkit, raid, sabotase,
  perlawanan pecah, kemerdekaan boneka, negara asal bangkit kembali, wilayah diserahkan,
  pembagian saat stalemate, milestone weariness "bergetar" → "di ambang kemenangan", dan
  peringatan morale partisan menipis).
- **Morale partisan**: perlawanan sekarang bisa **kalah** walau negara asalnya masih ada
  (penindasan, tentara kuat, penjajah kaya, integrasi berhasil diblokir).
- **Negara asal jatuh**: kalau negara hancur (di-annex atau kalah) saat perlawanan masih
  aktif, sisa partisan tetap berjuang: sabotase ekonomi, tekanan morale. Kalau penjajahnya
  kemudian hancur, **negara asal bisa hidup kembali (secede & revive)**.
  Negara yang sudah hancur tanpa perlawanan aktif **tidak** memunculkan pemberontakan baru.
- **Aneksasi di-nerf**: integrasi wilayah yang diduduki diblokir selama perlawanan aktif,
  dan saat partisan menang wilayah kembali (default `ReturnChance = 1.0`; bisa diturunkan
  kalau ingin sebagian tetap dicaed ke penjajah).
- **Konflik negara boneka**: boneka dengan loyalty/autonomy rendah memupuk unrest, memberi
  masalah ekonomi ke tuan-nya, dan bisa memicu **perang kemerdekaan** lalu dilepas.
- **Kalah bisa berakhir jadi boneka**: saat perlawanan partisan pecah, ada peluang
  (`PuppetOnDefeatChance`, default 35%) negara itu dipaksa tunduk dan menjadi **negara boneka**
  penjajah. Boneka baru ini loyalty-nya rendah, jadi siklus unrest → perang kemerdekaan bisa
  berjalan sendiri.
- **Stalemate**: kalau kedua pihak buntu terlalu lama, gencatan senjata ditandatangani:
  wilayah tetap seperti apa adanya (status quo) dan perlawanan beristirahat sementara.

## Instalasi

- DLL sudah terpasang & aktif di:
  `...\Ages of Conflict World War Simulator\BepInEx\plugins\GuerillaWarfare.dll`
- Untuk menonaktifkan tanpa menghapus: ganti ekstensi file menjadi `.dl`
  (`GuerillaWarfare.dl`). Kembalikan ke `.dll` untuk mengaktifkan lagi.
- Build ulang dari source: `dotnet build -c Release` (butuh .NET SDK; referensi game diambil
  dari folder instalasi Steam).

## Cara Kerja (ringkas)

1. **Resistance movement per pasangan (korban, penjajah)** dibuat saat perang dimulai atau
   saat ada wilayah yang diduduki.
2. **Intensity (0.2 – 2.0)** naik seiring porsi wilayah yang hilang, jumlah kota yang
   diduduki, dan apakah masih dalam perang.
3. **Raid berkala** (default tiap 2.2–4.2 detik, dibagi intensity):
   - Peluang membebaskan tile dipengaruhi terrain (Hutan/Bukit +15%, Gurun/Tundra +5%),
     kota (+10%), tetangga yang sudah dikuasai korban (+10%), dan combat efficiency penjajah.
   - Raid sukses: tile kembali ke pemilik sah, penjajah kehilangan gold, bisa turun combat
     efficiency, muncul asap/api, **war weariness** naik, dan morale partisan naik.
   - Raid gagal: penjajah kehilangan sedikit gold dan morale partisan turun.
   - Peluang raid lebih rendah dari v1.1, dan kalau tidak ada raid sukses selama ±12 detik,
     weariness penjajah **memulih** - partisan harus terus menekan untuk menang.
4. **Kota yang diduduki** mendapat tambahan RevoltProgress sehingga cenderung memberontak
   (memicu sistem revolt bawaan game).
5. **War weariness** juga naik perlahan tiap saat selama pendudukan berlangsung.

### Tiga akhir konflik (v1.2.0)

| Hasil | Pemicu | Akibat |
|---|---|---|
| **Partisan menang** | Weariness mencapai `ExhaustionToDefeat` | Penjajah dipaksa damai, wilayah kembali sesuai `ReturnChance` (default 100%), truce, korban dapat CE & gold |
| **Partisan kalah** | Morale partisan mencapai 0 | Perlawanan bubar, tambalan gerilya hilang, ada cooldown (`MoraleBrokenCooldown`) sebelum bisa bangkit lagi; ada peluang negara itu jadi boneka penjajah (`PuppetOnDefeatChance`). Di luar perang, wilayah yang diduduki **diserahkan permanen** ke penjajah (`DefeatCedesLand`) |
| **Stalemate** | Setelah `StalemateAfter` detik dan ±16 detik tanpa kemajuan dari kedua pihak | Gencatan senjata: damai dipaksa (kalau sedang perang), **wilayah dibagi dua per region utuh** (`StalemateSplitsLand`): setengah kembali, setengah diserahkan, truce, istirahat |

### Morale (alive homeland)

- Mulai `MoraleStart` (70), maksimum 100.
- Turun saat penjajah menindas revolt (`isSuppressingRevolts`), tentaranya kuat
  (combat efficiency ≤ 4), atau penjajah jauh lebih kaya.
- Naik saat tidak ditindas dan saat raid berhasil.
- Penjajah yang sibuk menangani revolt baru (`Temporary_RevoltSpawned`) mengurangi penindasan
  (perlawanan mendapat "distraksi").
- Saat penjajah mencoba mengintegrasikan wilayah yang diblokir perlawanan, morale partisan
  berkurang sedikit tiap 4 detik (`MoraleIntegrationLoss`) sebagai harga karena harus terus
  menahan wilayah itu.

### Negara asal jatuh (dead homeland)

- Hanya berlaku untuk **perlawanan yang sudah aktif sebelum negara hancur**. Negara yang
  di-annex/kalah tanpa perlawanan aktif tidak memunculkan pemberontakan baru.
- Sisa partisan melakukan **sabotase** berkala: gold penjajah dikuras, combat efficiency
  bisa turun, dan bisa memicu `Temporary_EconomicSlump` (penalti ekonomi bawaan game).
- Morale tetap dipantau: sabotase sukses menaikkan morale, gagal menurunkannya. Morale 0 =
  sisa perlawanan habis (permanen, tidak ada revival).
- Kalau penjajahnya hancur (dikalahkan negara lain) sementara masih ada tanah mati milik
  negara asal, negara asal **dihidupkan kembali** di wilayahnya: ibukota baru, tile diklaim
  ulang, mendapat `Temporary_NewNation`, dan muncul event "bangkit kembali".

### Konflik negara boneka

- Boneka dengan `Loyalty` ≤ 35 atau `Autonomy` ≤ 10 mulai menumpuk **unrest** (0–100).
- Selama unrest tinggi: loyalty turun, autonomy naik, tuan mendapat
  `Temporary_PuppetProblems`, dan muncul event unrest.
- Unrest 100 → boneka **mendeklarasikan perang kemerdekaan** ke tuan-nya. Kalau perang itu
  berakhir dan autonomy sudah cukup tinggi (≥ 70), boneka dilepas (merdeka); kalau tidak,
  unrest runtuh dan status boneka kembali.
- Kalau yang diduduki itu negara boneka, peluang raid partisan naik dan tuan boneka ikut
  kena masalah.
- **Kalah → boneka**: perlawanan yang pecah bisa berakhir dengan negara korban dipaksa
  menjadi boneka penjajah (peluang `PuppetOnDefeatChance`, default 0.35). Perang diakhiri
  lebih dulu, lalu boneka dipasang dengan loyalty sangat rendah (±30) dan autonomy rendah
  (±25), sehingga unrest kemungkinan besar langsung menumpuk lagi. Kalau perang kemerdekaan
  berikutnya dimenangkan dan autonomy cukup tinggi, boneka itu dilepas/merdeka.

### Patchy lands (v1.1.0)

Tile yang diduduki dan sedang dilawan gerilya tidak diwarnai rata, tapi digambar sebagai
**tambalan (patch) warna pemilik sah** di atas wilayah penjajah:

- Pola tambalan pakai value-noise 3 oktat yang di-seed per pasangan (korban, penjajah),
  jadi tiap konflik punya pola unik dan stabil (tidak berkedip acak).
- **Luas tambalan tumbuh seiring weariness**: dari bintik-bintik kecil (±4% saat weariness
  rendah) sampai ±90% wilayah saat weariness hampir penuh. Tile di dekat wilayah pemilik
  sah, hutan/bukit, dan kota lebih dulu memberontak.
- Tepi tambalan diberi **rim gelap ala tinta** supaya batasnya tegas; garis diagonal
  pendudukan bawaan game tetap ada di bagian yang masih dipegang penjajah dan memudar
  di dalam tambalan.
- **Animasi halus**: tepi tambalan bernafas dan berkilau per tile (refresh ±8×/detik).
- Tampil di peta politik normal (mode diplomasi/terrain tidak diubah).
- Tambalan juga tumbuh di wilayah mati milik negara yang sudah hancur selama sisa
  perlawanannya masih aktif.

## Counterplay

- **Penindasan revolt**: penjajah yang menindas revolt menurunkan morale partisan lebih cepat.
- **Kekuatan militer & kekayaan**: penjajah dengan CE tinggi dan gold banyak lebih sulit digulingkan.
- **Integrasi pendudukan**: diblokir selama perlawanan aktif (`BlockIntegration`), tapi
  selama cooldown setelah perlawanan pecah/stalemate, penjajah bisa mengintegrasikan wilayah.
- **Blitz**: habisi ibukota/korban sebelum weariness menumpuk.
- **Damai biasa**: perdamaian lewat menu normal menghentikan perang; pendudukan yang
  tersisa tetap "mendidih" pelan sampai diintegrasikan, dibebaskan, atau stalemate.

## Konfigurasi

File: `...\Ages of Conflict World War Simulator\BepInEx\config\aoc.guerillawarfare.cfg`
(bisa juga diubah dari menu Mod di dalam game / F8).

| Section | Key | Default | Arti |
|---|---|---|---|
| 1. General | `Enabled` | true | Aktif/nonaktifkan mekanik |
| 1. General | `TickInterval` | 0.25 | Detik waktu game antar tick simulasi (0.05–2) |
| 1. General | `CountryEvents` | true | Popup peta + entri World Chronicle untuk kejadian gerilya |
| 1. General | `PopupCooldown` | 2 | Jeda minimum antar popup minor (detik); Chronicle tetap mencatat semua |
| 2. Raids | `RaidIntervalMin` | 2.2 | Jeda minimum antar raid (dibagi intensity) |
| 2. Raids | `RaidIntervalMax` | 4.2 | Jeda maksimum antar raid |
| 2. Raids | `GoldDrainMin` / `GoldDrainMax` | 8 / 16 | Gold penjajah yang hilang per raid sukses |
| 2. Raids | `CeDegradeChance` | 0.10 | Peluang dasar penjajah turun combat efficiency |
| 3. War Weariness | `ExhaustionToDefeat` | 100 | Weariness yang dibutuhkan untuk memaksa penjajah mundur |
| 3. War Weariness | `PassiveExhaustion` | 0.6 | Pengali weariness pasif selama pendudukan |
| 3. War Weariness | `ExhaustionDecay` | 0.4 | Weariness yang pulih per detik kalau tidak ada raid sukses selama `RaidMemory` detik |
| 3. War Weariness | `RaidMemory` | 12 | Detik tanpa raid sukses sebelum penjajah mulai pulih |
| 3. War Weariness | `TruceAfterDefeat` | 60 | Lama truce setelah penjajah dipaksa mundur (detik) |
| 3. War Weariness | `RevoltGrowthMultiplier` | 1.0 | Pengali tambahan RevoltProgress kota yang diduduki |
| 3. War Weariness | `StalemateEnabled` | true | Aktifkan hasil stalemate (gencatan senjata status quo) |
| 3. War Weariness | `StalemateAfter` | 90 | Detik perlawanan sebelum stalemate bisa diputuskan (±16 detik tanpa kemajuan lagi) |
| 3. War Weariness | `DefeatCedesLand` | true | Saat kalah di luar perang, wilayah pendudukan jadi milik penjajah permanen |
| 3. War Weariness | `StalemateSplitsLand` | true | Saat stalemate, wilayah dibagi dua per region utuh: separuh kembali, separuh ke penjajah |
| 4. Visuals | `ShowTint` | true | Tampilkan patchy lands pada pendudukan yang dilawan gerilya |
| 4. Visuals | `TintStrength` | 0.85 | Kekuatan warna tambalan (0–1). 1 = warna pemilik sah nyaris penuh |
| 4. Visuals | `PatchSize` | 6 | Perkiraan ukuran tambalan dalam tile (2–24); kecil = tambalan kecil & banyak |
| 4. Visuals | `PatchMaxCoverage` | 0.90 | Porsi maksimum wilayah yang jadi tambalan saat weariness hampir penuh (0–1) |
| 4. Visuals | `PatchAnimation` | true | Tepi tambalan bernafas & berkilau halus (refresh ±8×/detik) |
| 5. Morale | `MoraleEnabled` | true | Partisan bisa kalah walau negara asalnya masih ada |
| 5. Morale | `MoraleStart` | 70 | Morale awal perlawanan baru (1–100) |
| 5. Morale | `MoraleSuppressionDrain` | 4.0 | Morale turun/detik saat penjajah menindas revolt |
| 5. Morale | `MoraleStrengthDrain` | 1.5 | Morale turun/detik saat tentara penjajah kuat (rating combat efficiency tinggi) |
| 5. Morale | `MoraleWealthDrain` | 0.8 | Morale turun/detik saat penjajah jauh lebih kaya |
| 5. Morale | `MoraleRegen` | 1.5 | Morale naik/detik saat tidak ditindas |
| 5. Morale | `MoraleRaidWinGain` | 5 | Morale naik saat raid berhasil |
| 5. Morale | `MoraleRaidLoss` | 6 | Morale turun saat raid gagal (×1.5 saat ditindas) |
| 5. Morale | `MoraleIntegrationLoss` | 2 | Morale turun saat penjajah mencoba integrasi yang diblokir (maks 1×/4 detik) |
| 5. Morale | `MoraleBrokenCooldown` | 45 | Detik cooldown setelah perlawanan pecah/stalemate |
| 5. Morale | `MoraleDistractionFactor` | 0.5 | Bagian penindasan yang dibatalkan saat penjajah sibuk revolt lain (0–1) |
| 6. Fallen Homeland | `DeadHomelandEnabled` | true | Sisa perlawanan tetap aktif setelah negara asal hancur |
| 6. Fallen Homeland | `ReturnChance` | 1.00 | Porsi wilayah yang kembali saat partisan menang (0–1). 1 = semua kembali |
| 6. Fallen Homeland | `BlockIntegration` | true | Blokir integrasi wilayah yang diduduki selama perlawanan aktif |
| 6. Fallen Homeland | `SabotageIntervalMin` / `Max` | 2.5 / 5.0 | Jeda antar sabotase sisa partisan |
| 6. Fallen Homeland | `SabotageSlump` | true | Sabotase bisa memicu `Temporary_EconomicSlump` |
| 6. Fallen Homeland | `SabotageMoraleGain` | 5 | Morale naik saat sabotase berhasil |
| 6. Fallen Homeland | `SabotageMoraleLoss` | 3 | Morale turun saat sabotase gagal (×1.5 saat ditindas) |
| 7. Puppet Unrest | `PuppetUnrestEnabled` | true | Aktifkan konflik negara boneka |
| 7. Puppet Unrest | `PuppetLoyaltyThreshold` | 35 | Boneka dengan loyalty ≤ ini mulai unrest |
| 7. Puppet Unrest | `PuppetAutonomyThreshold` | 10 | Boneka dengan autonomy ≤ ini mulai unrest |
| 7. Puppet Unrest | `PuppetUnrestGrowth` | 1.5 | Unrest dasar/detik (0–100; 100 = perang kemerdekaan) |
| 7. Puppet Unrest | `PuppetReleaseAutonomy` | 70 | Autonomy minimum agar boneka dilepas setelah perang kemerdekaannya |
| 7. Puppet Unrest | `PuppetLiegePenalty` | true | Tuan kena `Temporary_PuppetProblems` selama bonekanya gelisah |
| 7. Puppet Unrest | `PuppetOccupierRaidBonus` | 0.08 | Bonus peluang raid saat penjajah adalah boneka |
| 7. Puppet Unrest | `PuppetOnDefeatChance` | 0.35 | Peluang perlawanan yang pecah berakhir negara itu jadi boneka penjajah (0 = mati) |

Contoh: ingin gerilya lebih cepat menang → turunkan `ExhaustionToDefeat` (mis. 50–70)
atau naikkan `PassiveExhaustion`. Ingin lebih lambat → naikkan `ExhaustionToDefeat`.
Ingin tambalan lebih tegas → naikkan `TintStrength` ke 1.0; ingin tambalan lebih besar
dan sedikit → naikkan `PatchSize` (mis. 10–12); ingin tambalan tidak bergerak →
`PatchAnimation = false`. Ingin wilayah sisanya tetap dicaed ke penjajah →
turunkan `ReturnChance` (mis. 0.8 = 80% kembali).

Catatan: nilai yang sudah tersimpan di `aoc.guerillawarfare.cfg` tidak berubah otomatis
saat default di kode berubah. Ubah manual atau hapus file cfg-nya lalu jalankan ulang game.

## Log

Log mod ada di `BepInEx\LogOutput.log`, dicari dengan prefix `[GuerillaWarfare]`, berisi
waktu game `[t=..s]`, pengumuman perlawanan, raid sukses, sisa partisan, sabotase, unrest
boneka, perang kemerdekaan, `WORN DOWN` (partisan menang), `BROKEN` (partisan kalah),
`STALEMATE`, `becomes a puppet` (kalah lalu jadi boneka), `ceded to ... for good`
(wilayah diserahkan setelah kalah), `Stalemate settlement ... returned ... ceded`, dan
`RISES AGAIN` (negara asal dihidupkan kembali).

## Struktur Proyek

- `GuerillaWarfare.csproj` — proyek .NET Framework 4.7.2, referensi BepInEx, 0Harmony,
  Assembly-CSharp, UnityEngine.
- `Plugin.cs` — entri BepInEx (config + loop `Update`).
- `GuerrillaCore.cs` — simulasi gerilya: raid, morale, dead homeland, sabotase, revival,
  unrest boneka, stalemate, pembebasan, patchy lands.
- `CountryEvents.cs` — popup & World Chronicle (tipe log kustom 100–110, ikon, lokalisasi).
- `Patches.cs` — patch Harmony: `MapDisplayFunctions.BaseMapMode` (tint),
  `LandTile.ConquestThisTile` (pemicu resistensi saat tile ditaklukkan),
  `Events.DestroyNation` (negara jatuh / penjajah hancur), `NationLogic.TryToIntegrateOccupations`
  (blokir integrasi), `HistoryLogItem.GetKey` & `HistoryLogManager.GetSprite` (Chronicle),
  `LocalizationSystem.Localize` (fallback teks), `Map.CreateMapFromGameData` /
  `Map.CreateEmptyMap` (reset state).
