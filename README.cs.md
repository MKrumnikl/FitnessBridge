# FitnessBridge

[![Generated with GPT 6.3 Astra](https://img.shields.io/badge/Generated_with-GPT_6.3_Astra-10A37F)](#vývoj-s-pomocí-ai)
[![License GPL-3.0-or-later](https://img.shields.io/badge/License-GPLv3%2B-blue)](LICENSE)
![Platform Windows](https://img.shields.io/badge/Platform-Windows-0078D4)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
[![Tests for v1.0.0: 100 passed](https://img.shields.io/badge/Tests_v1.0.0-100_passed-brightgreen)](https://github.com/MKrumnikl/FitnessBridge/releases/tag/v1.0.0)

[English version](README.md)

Pasivní most z BLE do VR. Anglické rozhraní Windows Forms, Windows 10 od verze 2004 (build 19041) nebo Windows 11 x64. Pro fyzický trenažér je potřeba adaptér BLE. Po rozbalení archivu pro Windows x64 spusťte FitnessBridge.exe. Obsahuje i runtime. Aplikace je nepodepsaná a místní zásady Windows mohou její spuštění omezit.

![FitnessBridge v režimu simulace](docs/dashboard.png)

## Sestavení

V kořeni projektu s .NET 10 SDK a přístupem k NuGet pro Windows SDK a runtime balíčky spusťte v PowerShellu

~~~powershell
dotnet build FitnessBridge.slnx -c Release
dotnet run --project FitnessBridge.Tests -c Release
dotnet run --project FitnessBridge -c Release
dotnet publish FitnessBridge -r win-x64 -c Release --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
~~~

Testy jsou konzolový program. Při chybě skončí výjimkou. Vyžadují Windows a povolený UDP loopback. Adresář example_app není součástí řešení. Nastavení cíle, mapování, kola a reconnectu se ukládá při zavření do %LOCALAPPDATA%\FitnessBridge\settings.json. Vysílání se po startu vždy zapíná ručně.

## Rychlý test

1. Nastavte IPv4 nebo hostname a port VR aplikace. Test zero odešle při vypnutém vysílání jediný paket s vrSpeed 0.
2. Zapněte SIMULATION (odpojí BLE), nastavte Target km/h a případně Ramp pro změnu o 2 km/h za sekundu. Start UDP zahájí přenos. Sledujte Preview, Last vrSpeed a počet paketů. Počet potvrzuje lokální odeslání, nikoli doručení.
3. Stop motion nastaví okamžitě nulu. Chcete-li před ukončením předat nulu, počkejte na Last vrSpeed 0 a až potom použijte Stop UDP. Stop UDP pouze vypne vysílání.

## Připojení

Vypněte simulaci, probuďte trenažér a uvolněte případné spojení s telefonem. Pro CSC zadejte před připojením skutečný obvod kola v mm (výchozí 2100). Scan → vyberte zařízení podle názvu a adresy → Connect. Případné párování proveďte ve Windows. Auto reconnect opakuje pokus po 5 s na stejné adrese. Pokud se adresa mění, opakujte Scan. Disconnect ukončí spojení. Aplikace neovládá pohon ani odpor.

- [Bluetooth SIG FTMS 1.0.1](https://www.bluetooth.com/specifications/specs/fitness-machine-service-1-0-1/) – 1826, Treadmill 2ACD, Indoor Bike 2AD2, Cross Trainer 2ACE. Rychlost v setinách km/h, little endian. Příznak More Data vynechává rychlost a neobnovuje její čas. Volitelná pole se čtou podle příznaků, doplňkové údaje zobrazují poslední známé hodnoty. Neplatné délky se odmítají.
- [Bluetooth SIG CSC](https://www.bluetooth.com/specifications/specs/cycling-speed-and-cadence-service-1-0/) – 1816 / 2A5B. Rozdíl otáček kola krát obvod v metrech dělený časem v sekundách krát 3,6. Čas události má 1024 tiků za sekundu. Potřeba dvou různých vzorků. Samotné kliky poskytují pouze kadenci. Pomalé otáčky mohou překročit časový limit.
- Při souběhu má čerstvá FTMS rychlost přednost před CSC. Přes Toggle subscription lze ostatní zdroje vypnout.

## UDP podle TheraTest1

V example_app/TheraTest1/TheraTest1/Form1.cs volá timer1_Tick metodu sendUDP() zvlášť pro cycling a přijímající ESP8266. Designer nastavuje 500 ms. Bez obou zdrojů běžná větev nic neposílá. Nulový vstup prochází mapováním stejně jako ostatní hodnoty. Samostatné přetížení s FakeCycling je určeno pro zpětnou vazbu VR beatrate, používá camelCase a náhodná data. Pro BLE i simulaci používáme běžnou větev. Původní port 3001 slouží příjmu, výchozí cíl vysílání je 127.0.0.1:3002.

Jeden ASCII datagram bez závorek, BOM či konce řádku, čas UTC v unixových sekundách

~~~text
"sensor_id":"TheraVRBridge","signal_strength":"99","has_signal":true,"vrSpeed":21,"pulseRate":50,"timestamp":1700000000
~~~

Při dostupné čerstvé kadenci před timestamp přibývá "deviceID":"FitnessBridge","currentRPM":60, podle kratší varianty ESP. Ostatní údaje původní DLL se nevymýšlejí. pulseRate 50 a signal_strength 99 jsou původní konstanty. Příjemce vyžadující konkrétní deviceID nebo všechna pole DLL je třeba ověřit ve VR.

Původní recalculateInputToOutput mapuje volitelný vstup (typicky RPM) mezi dvěma rozsahy a výsledek převede na int bez zaokrouhlení či omezení na horní mez. Profily mohou rozsahy změnit. Nový vstup je km/h, oba počátky jsou pevně 0. Výchozí rozsah je 0–15 km/h → 0–1200 VR jednotek. 5,42 km/h tak dá 433. Uložené hodnoty mají přednost. Pro požadovaných 100 VR jednotek při 10 km/h nastavte Map na 10 a 100. Převod RPM na fyzickou rychlost ze zdroje určit nelze.

Před prvním vzorkem se čeká. Skutečná nula se vysílá opakovaně. Po 3 sekundách bez rychlosti nebo při ztrátě zdroje se po předchozím přenosu jednou odešle nula a vysílání čeká na nová data. UDP nezaručuje doručení ani této nuly. Provoz na LAN je nešifrovaný.

## Diagnostika a rozšíření

Scan zaznamená adresu, RSSI a reklamní sekce ve formátu typ=hex. Po Connect najděte službu a charakteristiku v seznamu GATT. Read přečte vybranou hodnotu. Toggle subscription přepíná Notify nebo Indicate, ON označuje aktivní odběr. Jediné konfigurační zápisy jsou do descriptoru odběru. Některá zařízení vyžadují proprietární inicializaci, kterou aplikace neprovádí.

U neznámého stroje zaznamenejte klid, několik úseků se známou konstantní rychlostí a zastavení. Poznamenejte si časy změn a hodnoty na displeji. Export JSON uloží posledních 50 000 záznamů včetně Time, Service, Characteristic a Hex, okno ukazuje posledních 500. Clear smaže i historii exportu. Export může obsahovat identifikátory okolních zařízení.

V Protocols.cs implementujte IFitnessProtocolDecoder a zaregistrujte dvojici UUID v Protocols.Create. Vracejte Telemetry s rychlostí v km/h, null pro chybný rámec a Speed=null při chybějící rychlosti. Přidejte referenční pakety a hraniční případy do FitnessBridge.Tests. Neznámé UUID zůstávají pouze v diagnostice.

Automatické testy používají syntetická data. Fyzické BLE, konkrétní model VIFITO, skutečný VR přijímač a přesnost kalibrace nebyly ověřeny.


## Vývoj s pomocí AI

Michal Krumnikl definoval požadavky, poskytl funkční referenční implementace a ověřil připojení fyzických zařízení. GPT 6.3 Astra mu pomáhal s návrhem architektury a uživatelského rozhraní, psaním a úpravami kódu, automatizovanými testy a dokumentací.

Štítek testů uvádí výsledek pro [verzi 1.0.0](https://github.com/MKrumnikl/FitnessBridge/releases/tag/v1.0.0), u které prošlo všech 100 automatizovaných kontrol. Údaj se při dalších změnách kódu automaticky neaktualizuje.

## Autor a licence

Copyright © Michal Krumnikl (michal.krumnikl@vsb.cz). Vytvořeno s pomocí GPT 6.3 Astra.

FitnessBridge a jeho testy jsou dostupné pod GNU GPL verze 3 nebo novější (GPL-3.0-or-later), bez záruky. Úplný text je v [LICENSE](LICENSE). Při distribuci EXE poskytněte také odpovídající zdrojové kódy v souladu s oddílem 6 GPL. Původní example_app není součástí tohoto vydání. Licence a oznámení přibalených komponent najdete v okně About a v adresáři FitnessBridge/Licenses.

## Garmin Venu 3 a oxymetr BerryMed BM1000C

Každý senzor má nezávislé BLE spojení. Fungují současně s trenažérem, při simulaci rychlosti i samostatně. Python ani běžící původní skripty nejsou potřeba. Pokud skripty běží, ukončete je před připojením.

1. Na hodinkách zapněte vysílání tepu přes Bluetooth. Zapněte oxymetr a nasaďte ho na prst.
2. Stiskněte Scan. Ve společném seznamu BLE device vyberte Venu 3 a použijte Connect Venu. Připojení zastaví skenování, seznam zůstane dostupný.
3. Vyberte BerryMed a použijte Connect BerryMed. Pokud zařízení v seznamu chybí, zopakujte Scan. Pro trenažér použijte Connect v řádku Trainer. Odpojení platí vždy pro daný řádek. Auto reconnect je společná volba.
4. Zkontrolujte bpm, u BerryMed také SpO₂ a Pleth. Stale znamená nejméně 3 sekundy bez čerstvého vzorku. No valid signal označuje neplatný vzorek. Poslední tep se neopakuje.
5. Start UDP zapne společný cíl pro všechny zdroje, Stop UDP je vypne. Packets počítá všechny úspěšně odeslané zprávy. Last vrSpeed patří jen trenažéru. Simulace mění pouze rychlost, připojené senzory nadále posílají skutečná data.

### Formát dat ze senzorů

Samostatné UTF-8 datagramy bez vnějších závorek kopírují heartrate_venu.py a oxymetr.py. Čas odpovídá místnímu času příjmu. Jeden platný vzorek vytváří jeden datagram, u oxymetru může jít až o 100 zpráv za sekundu. Interval 500 ms a konstantní pulseRate v TheraVRBridge zůstávají beze změny.

~~~text
"sensor_id":"VENU3","signal_strength":"1","has_signal":true,"pulse_rate":72,"timestamp":"2026-01-15 12:34:56.123456"
"sensor_id":"BM1000C","signal_strength":"1","has_signal":true,"spo2":98,"pleth":50,"pulse_rate":140,"bargraph":50,"timestamp":"2026-01-15 12:34:56.123456"
~~~

Venu používá Heart Rate Measurement (180D/2A37). Profil lze vybrat ručně i pro jiný kompatibilní senzor, jeho zprávy pak také nesou označení VENU3. BerryMed používá pětibajtové rámce přes Transparent UART podle [knihovny Adafruit](https://github.com/adafruit/Adafruit_CircuitPython_BLE_BerryMed_Pulse_Oximeter). Pro kompatibilitu bargraph opakuje pleth. Oproti skriptu aplikace vynechává také chybějící kontakt, neplatný puls a SpO₂ nad 100. Jiné protokoly oxymetrů nejsou implementovány.

Diagnostika ukládá surové notifikace obou senzorů. V seznamu se zobrazuje jen část rychlých notifikací BerryMed, export zachovává všechny do limitu historie. Export a UDP obsahují osobní údaje o měření. Používejte důvěryhodnou síť. Testy ověřují syntetické rámce a místní UDP, nikoli fyzické senzory.

### Rychlost VR z tepu

Bez trenažéru, s vypnutým Use ESP8266 a s vypnutou simulací připojte právě jeden senzor (Venu nebo BerryMed). V řádku Pulse map nastavte dolní a horní mez tepu v bpm a výstupní rozsah VR. Nastavení se při zavření uloží odděleně od mapování trenažéru. Po Start UDP se kromě samostatných zpráv senzoru vysílá každých 500 ms také TheraVRBridge s přepočteným vrSpeed.

Výchozí 0–180 bpm → 0–1200 VR znamená 90 bpm → 600 VR. Pro nulový pohyb do 60 bpm zadejte například 60–180 bpm → 0–1200 VR. Pak 120 bpm odpovídá 600 VR. Pod dolní mezí je výstup nulový. Nad horní mezí pokračuje přímka stejně jako u trenažéru. Výsledek se ořízne na celé číslo.

Simulace a připojený trenažér mají přednost i při nulové rychlosti. Při odpojení trenažéru se může automaticky aktivovat pohyb podle tepu. Se dvěma připojenými senzory se tep na rychlost nepřevádí. Při ztrátě jediného zdroje, neplatném měření nebo po 3 sekundách bez nových dat odešle aplikace při nejbližším intervalu jednou nulovou rychlost a čeká na další platný zdroj.

## CSV záznam a příjem z VR

1. Připojte požadovaná zařízení. Zapněte **Log VR** pro příjem zpráv z VR. Výchozí port 3001 odpovídá původnímu TheraTest1. VR musí posílat na IPv4 adresu počítače s FitnessBridge. Pokud běží na stejném PC, použijte 127.0.0.1. Port 3002 zůstává výchozím cílem pro opačný směr.
2. Vyberte **Start CSV** a nový název souboru. Potvrzením přepsání existujícího souboru nahradíte jeho obsah. Příjem běží na všech místních IPv4 rozhraních během nahrávání s Log VR nebo při zapnutém Use ESP8266. Použijte důvěryhodnou síť. Jestliže port používá jiný program, změňte ho i ve VR nebo zrušte Log VR pro záznam samotných senzorů.
3. **Start UDP** je nezávislé vysílání do VR. Pro samotný záznam není nutné. Sledujte počet zapsaných řádků, počet přijatých VR datagramů, neplatných zpráv a poslední přijatý úhel. Úhel pouze zaznamenáváme, trenažér se jím neřídí.
4. **Stop CSV** ukončí záznam a dopíše frontu. Totéž proběhne při normálním zavření aplikace. Při chybě zápisu nebo přeplnění fronty se záznam zastaví a důvod se objeví v diagnostice. Nový záznam se po restartu nespustí automaticky.

CSV používá UTF-8 s BOM, čárku jako oddělovač a desetinnou tečku. V českém Excelu použijte import Z textu/CSV s oddělovačem čárka a pro desetinná čísla zvolte anglické národní prostředí. Každý řádek představuje jednu událost nebo souhrn příjmu z VR za 100 ms. Při porovnávání zdrojů použijte time_utc (čas přijetí či odeslání v UTC) a source. Prázdné pole znamená chybějící údaj, nikoliv nulu. Na rozdíl od původního sekundového výpisu se nekopírují stará měření do dalších řádků. Zápis na pozadí se průběžně vyprazdňuje přibližně po sekundě.

| source | Obsah |
|---|---|
| VR | vr_sender, setAngle, původní timestamp, sensor_id, pulse_rate, total_pulses a celý UTF-8 datagram ve vr_raw včetně dalších polí. Podporován je JSON objekt i fragment bez vnějších závorek. |
| VR_INVALID | Interval bez platného JSON, poslední neplatný text a adresa odesílatele. |
| FTMS Treadmill / Bike / Cross, CSC | Bluetooth adresa v device a dostupná data konkrétního rámce. Rychlost a průměr v km/h, kadence a průměr v rpm, metry, výkon a průměr ve W, sklon v %, tep, kcal, kcal/h, kcal/min, uplynulý a zbývající čas v sekundách, MET, převýšení a síla v N podle typu stroje. |
| VENU3 / BM1000C | Platná měření heart_bpm. Navíc spo2_pct a pleth u oxymetru. |
| Simulation | Rychlost simulátoru během simulace, zhruba desetkrát za sekundu. |
| UDP_OUT | Úspěšně odeslané vrSpeed, původ hodnoty ve sloupci device včetně testovací nuly a ztráty signálu. |

Při vysoké frekvenci oxymetru soubor rychle roste. Historie diagnostiky CSV neomezuje. Záznam obsahuje osobní měření, adresy a zprávy ze sítě. Text začínající znakem vzorce se při exportu chrání apostrofem. Soubory ukládejte mimo veřejně sdílené složky.

### Agregace VR na 10 Hz

Příjem UDP zpracuje každý doručený datagram. CSV obsahuje jeden řádek za neprázdný interval 100 ms pro každou kombinaci IP adresy a sensor_id. Zdrojový port se při seskupování ignoruje. Při zastavení se dopíše i poslední kratší interval. Čítače v okně stále ukazují jednotlivé datagramy. Záznam senzorů a vysílání do VR se nemění.

- vr_packets a vr_invalid udávají počet přijatých a z toho neplatných zpráv.
- angle_samples udává počet číselných hodnot setAngle. Sloupce setAngle_mean, setAngle_min a setAngle_max obsahují jejich aritmetický průměr, minimum a maximum. Bez hodnoty úhlu zůstávají statistiky prázdné.
- time_utc, setAngle, timestamp a vr_raw odpovídají poslední platné zprávě ve skupině. Jednotlivé dřívější zprávy v intervalu se neukládají. Při porovnávání s jinými senzory řaďte podle time_utc.

## Wi-Fi Hallův senzor ESP8266

1. Nastavte v senzoru jako cíl IPv4 adresu počítače s FitnessBridge a UDP port 3001. V sekci **UDP input & CSV recording** nastavte stejný port a zaškrtněte **Use ESP8266**. BLE ani spuštěné CSV nejsou potřeba. Příjem používá společný port s VR. Před změnou portu zastavte CSV a vypněte Use ESP8266.
2. V **VR speed mapping** upravte řádek **Hall**. Výchozí převod 0–100 RPM → 0–1200 VR jednotek dává při 75 RPM hodnotu 900. Výstup se ořízne na celé číslo a nad horní mezí pokračuje lineárně. Pro původní výchozí rozsah TheraTest1 nastavte 50 a 200. Kalibrace a port se ukládají, použití senzoru se zapíná ručně.
3. **Start UDP** posílá rychlost každých 500 ms na výstupní adresu (výchozí 127.0.0.1, port 3002). Zpráva TheraVRBridge obsahuje deviceID ESP8266RPM a currentRPM. Přednost má simulace, pak připojený BLE trenažér, pak zapnutý Hallův senzor a nakonec samostatný tepový senzor. Při zapnutém Hallově režimu je mapování tepu pozastavené i při výpadku. Po 3 sekundách bez vzorku nebo při neplatné hodnotě se po předchozím vysílání odešle jednou nula. Platné nulové otáčky se vysílají průběžně.
4. **Start CSV** zapisuje každý přijatý rámec ESP8266RPMHALL samostatně, i při aktivním BLE trenažéru. Přepínač **Log VR** přidává agregované zprávy VR. Pokud port běží jen pro záznam VR, rámce ESP se také uloží, ale neřídí rychlost. **Stop CSV** nevypne samostatně zapnutý Hallův senzor.

Příklad datagramu UTF-8 (lze i bez krajních závorek)

~~~json
{"sensor_id":"ESP8266RPMHALL","pulse_rate":75,"timestamp":123456789,"total_pulses":456,"has_signal":true,"signal_strength":-60}
~~~

Podle původní aplikace je pulse_rate přímo nezáporný celočíselný počet otáček za minutu. Výpočet nepoužívá rozdíl počítadel ani předpokládanou délku dráhy. CSV obsahuje cadence_rpm, původní pulse_rate, timestamp, total_pulses, případné has_signal a signal_strength, adresu ve vr_sender a původní text ve vr_raw. Neplatné rámce s rozpoznaným ID jsou ESP8266_INVALID. Čerstvost se určuje podle času příjmu. Předpokládá se jeden senzor na portu, při více vysílačích se stejným ID se použije poslední přijatá zpráva.
