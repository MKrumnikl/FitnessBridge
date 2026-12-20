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
