# FitnessBridge

Pasivní most z BLE do VR. Anglické rozhraní Windows Forms, Windows 10 od verze 2004 (build 19041) nebo Windows 11 x64. Pro fyzický trenažér je potřeba adaptér BLE. Samostatný publish/FitnessBridge.exe obsahuje runtime. Aplikace je nepodepsaná a místní zásady Windows mohou její spuštění omezit.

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

Bez trenažéru a s vypnutou simulací připojte právě jeden senzor (Venu nebo BerryMed). V řádku Pulse map nastavte dolní a horní mez tepu v bpm a výstupní rozsah VR. Nastavení se při zavření uloží odděleně od mapování trenažéru. Po Start UDP se kromě samostatných zpráv senzoru vysílá každých 500 ms také TheraVRBridge s přepočteným vrSpeed.

Výchozí 0–180 bpm → 0–1200 VR znamená 90 bpm → 600 VR. Pro nulový pohyb do 60 bpm zadejte například 60–180 bpm → 0–1200 VR. Pak 120 bpm odpovídá 600 VR. Pod dolní mezí je výstup nulový. Nad horní mezí pokračuje přímka stejně jako u trenažéru. Výsledek se ořízne na celé číslo.

Simulace a připojený trenažér mají přednost i při nulové rychlosti. Při odpojení trenažéru se může automaticky aktivovat pohyb podle tepu. Se dvěma připojenými senzory se tep na rychlost nepřevádí. Při ztrátě jediného zdroje, neplatném měření nebo po 3 sekundách bez nových dat odešle aplikace při nejbližším intervalu jednou nulovou rychlost a čeká na další platný zdroj.
