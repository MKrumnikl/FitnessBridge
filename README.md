# FitnessBridge

[![Generated with GPT 6.3 Astra](https://img.shields.io/badge/Generated_with-GPT_6.3_Astra-10A37F)](#ai-assisted-development)
[![License GPL-3.0-or-later](https://img.shields.io/badge/License-GPLv3%2B-blue)](LICENSE)
![Platform Windows](https://img.shields.io/badge/Platform-Windows-0078D4)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
[![Tests for v1.0.0: 100 passed](https://img.shields.io/badge/Tests_v1.0.0-100_passed-brightgreen)](https://github.com/MKrumnikl/FitnessBridge/releases/tag/v1.0.0)

[Česká verze](README.cs.md)

FitnessBridge is a Windows desktop app that converts fitness sensor readings into movement speed for a VR application. It reads Bluetooth Low Energy (BLE) devices and an ESP8266 Hall sensor, sends telemetry over UDP, and records sensor data and VR feedback to CSV. It never controls the trainer's motor, incline, or resistance.

![FitnessBridge showing a simulated speed of 5.42 km/h and a preview of 433 VR units](docs/dashboard.png)

## Quick start without hardware

Extract the Windows x64 release ZIP and run `FitnessBridge.exe`, or [build from source](#build-and-test). The self-contained executable includes the .NET runtime. Local Windows application control policies may restrict unsigned executables.

1. In **UDP output**, enter the IPv4 address or hostname and port of your VR receiver. The default is `127.0.0.1:3002` for a receiver on the same PC. With streaming off, **Test zero** sends one speed packet with `vrSpeed` set to zero.
2. In **Speed simulator**, select **Simulation** and set **Target** to 5 km/h. The default mapping should show **Preview 400**. Enable **Ramp 2 km/h per second** to change speed gradually.
3. Select **Start UDP**. Check **Last vrSpeed** and **Packets**. The counter includes all locally sent datagrams. It cannot confirm delivery.
4. Select **Stop motion** and wait for **Last vrSpeed** to show zero before selecting **Stop UDP**. Stopping transmission alone does not send a final zero.

Simulation disconnects the BLE trainer. Connected pulse sensors continue to report real measurements.

## Network settings

| Direction | Default | What uses it |
| --- | --- | --- |
| FitnessBridge → VR | `127.0.0.1:3002` | Speed and separate pulse sensor messages |
| VR → FitnessBridge | UDP 3001 | Feedback recorded while **Log VR** and CSV recording are active |
| ESP8266 → FitnessBridge | UDP 3001 | Hall sensor readings on the same input socket |

For a remote sender, use the IPv4 address of the PC running FitnessBridge. The input socket listens on all local IPv4 interfaces while **Use ESP8266** is enabled or CSV recording is active with **Log VR** selected. To change the input port, stop CSV recording and disable **Use ESP8266** first. Update the sending devices to match.

Use a trusted network. UDP traffic is unencrypted, and recordings can contain personal measurements, device addresses, and network messages.

## Connect a device

### BLE trainer

Use a BLE adapter on Windows 10 version 2004 (build 19041) or later, or Windows 11 x64. Turn off **Simulation**, wake the trainer, and disconnect any phone app that holds the connection. Pair in Windows if required.

1. For a cycling speed sensor, enter the actual **CSC wheel circumference** in millimetres before connecting. The default is 2100 mm.
2. Select **Scan**, choose the device by name and address, then select **Connect trainer**.
3. Check **Live telemetry** and the **GATT** list. Select **Start UDP** when ready.

**Auto reconnect** retries the same Bluetooth address after five seconds. Scan again if the address changes. Each **Disconnect** button applies to its own device.

| Protocol | Service / characteristic | Interpretation |
| --- | --- | --- |
| [Fitness Machine Service (FTMS)](https://www.bluetooth.com/specifications/specs/fitness-machine-service-1-0-1/) | `1826` / Treadmill `2ACD`, Indoor Bike `2AD2`, Cross Trainer `2ACE` | Little-endian speed in 0.01 km/h units. Flags identify optional fields. A **More Data** frame omits speed and does not refresh its timestamp. |
| [Cycling Speed and Cadence (CSC)](https://www.bluetooth.com/specifications/specs/cycling-speed-and-cadence-service-1-0/) | `1816` / `2A5B` | Speed requires two distinct wheel events. Crank events alone provide cadence. |

CSC speed in km/h equals the change in wheel revolutions multiplied by wheel circumference in metres and 3.6, divided by elapsed seconds. The event clock runs at 1024 ticks per second. Slow wheel events can exceed the freshness timeout. Fresh FTMS speed takes priority over CSC. Use **Toggle subscription** to disable an unwanted feed.

### Garmin Venu 3 and BerryMed BM1000C

The watch and oximeter have independent BLE connections. You can use both with a trainer or the simulator. No Python installation is required. Close any running reference scripts before connecting.

1. Enable Bluetooth heart rate broadcasting on the watch. Switch on the oximeter and place it on a finger.
2. Select **Scan**, choose the watch in the shared list, then select **Connect Venu**.
3. Choose the oximeter and select **Connect BerryMed**. Connecting stops the scan but keeps the device list. Scan again if necessary.
4. Check the heart rate in bpm and, for BerryMed, SpO₂ and Pleth. **Stale** means no fresh reading for at least three seconds. **No valid signal** indicates an invalid sample.

The Venu profile reads the standard Heart Rate Measurement characteristic (`180D` / `2A37`). Other compatible sensors connected through this profile also use the outgoing ID `VENU3`. BerryMed uses five-byte Transparent UART frames as described by the [Adafruit library](https://github.com/adafruit/Adafruit_CircuitPython_BLE_BerryMed_Pulse_Oximeter). Missing finger contact, invalid pulse readings, and SpO₂ values above 100 are rejected. Other oximeter protocols are unsupported.

### ESP8266 Wi-Fi Hall sensor

Configure the ESP8266 to send UDP to the FitnessBridge PC on port 3001. In **UDP input & CSV recording**, confirm the port and select **Use ESP8266**. Neither BLE nor CSV recording is required. The dashboard shows RPM, total pulses, the sensor timestamp, and the sender's address when available.

The input accepts a UTF-8 JSON object or the same fields without outer braces.

~~~json
{"sensor_id":"ESP8266RPMHALL","pulse_rate":75,"timestamp":123456789,"total_pulses":456,"has_signal":true,"signal_strength":-60}
~~~

For this sensor, `pulse_rate` is a non-negative integer in **revolutions per minute**. FitnessBridge reads RPM directly and uses the local arrival time to determine freshness. It does not derive speed from the pulse counter. Use one Hall sensor per port. If several senders use the same ID, the latest message takes precedence.

## Map measurements to VR speed

The **VR speed mapping** panel has three independent linear scales.

| Row | Default input | Default output | Example |
| --- | --- | --- | --- |
| Speed | 0–15 km/h | 0–1200 VR units | 5.42 km/h → 433 |
| Pulse | 0–180 bpm | 0–1200 VR units | 90 bpm → 600 |
| Hall | 0–100 RPM | 0–1200 VR units | 75 RPM → 900 |

Results are truncated to whole numbers. Values above the input maximum continue along the same line. For zero movement up to 60 bpm, set **Pulse** to 60–180 bpm and the output to 1200. At 120 bpm the result is 600. To reproduce the original TheraTest1 RPM scale, set **Hall** to 50 RPM and 200 VR units.

FitnessBridge selects the first eligible speed source in this order.

1. Simulation.
2. A connected BLE trainer, even at zero speed.
3. The ESP8266 when **Use ESP8266** is selected. This mode reserves speed control even if the Hall signal drops.
4. Exactly one connected pulse sensor. With both sensors connected, pulse-based movement pauses. Each sensor still sends its own measurements.

Disconnecting a trainer can activate the next eligible source. Before the first valid speed, FitnessBridge waits. A measured zero is sent repeatedly. When an active source becomes unavailable and no replacement is eligible, FitnessBridge sends one zero at the next transmission interval and waits for fresh data. Speed and pulse readings expire after three seconds. UDP cannot guarantee delivery of the stop packet.

## UDP message formats

These examples show complete outgoing datagrams. Each is a sequence of JSON fields **without outer braces**, a byte order mark, or a trailing newline.

### Speed

FitnessBridge uses the regular `sendUDP()` format from the reference TheraTest1 application. It sends one ASCII speed datagram every 500 ms while data is available. The timestamp is Unix time in UTC seconds.

~~~text
"sensor_id":"TheraVRBridge","signal_strength":"99","has_signal":true,"vrSpeed":433,"pulseRate":50,"timestamp":1700000000
~~~

The legacy constants are `pulseRate` 50 and `signal_strength` "99". With fresh trainer cadence, FitnessBridge inserts `"deviceID":"FitnessBridge","currentRPM":60` before the timestamp. Hall mode uses the original ESP8266 device ID.

~~~text
"sensor_id":"TheraVRBridge","signal_strength":"99","has_signal":true,"vrSpeed":900,"pulseRate":50,"deviceID":"ESP8266RPM","currentRPM":75,"timestamp":1700000000
~~~

The reference application's separate `FakeCycling` overload used random values for VR beat-rate feedback. FitnessBridge omits those fields and unavailable proprietary DLL measurements. Check compatibility if your receiver requires a specific device ID or the full DLL payload.

### Pulse sensors

Each valid sample produces one UTF-8 datagram, following the reference scripts `heartrate_venu.py` and `oxymetr.py`. Timestamps use local arrival time. For compatibility, `bargraph` repeats `pleth`. The oximeter can produce up to 100 messages per second.

~~~text
"sensor_id":"VENU3","signal_strength":"1","has_signal":true,"pulse_rate":72,"timestamp":"2026-01-15 12:34:56.123456"
"sensor_id":"BM1000C","signal_strength":"1","has_signal":true,"spo2":98,"pleth":50,"pulse_rate":140,"bargraph":50,"timestamp":"2026-01-15 12:34:56.123456"
~~~

## Record CSV and VR feedback

1. Connect the devices you want to record. Select **Log VR** to include incoming VR feedback. The input accepts JSON objects and fragments without outer braces.
2. Select **Start CSV** and choose a file. Confirming an overwrite replaces the existing contents. Recording works independently of **Start UDP**.
3. Monitor the row count, incoming VR datagrams, invalid messages, and last received angle. Feedback is recorded only. It never changes trainer settings.
4. Select **Stop CSV** to flush pending rows. Closing the app normally also finishes the recording. An active Hall receiver continues after **Stop CSV**.

If the port is busy, choose a free port on both ends. For BLE-only recording, clear **Log VR** and **Use ESP8266**. A write failure or full queue stops recording and reports the reason in the event log.

CSV files use UTF-8 with a BOM, comma separators, and a decimal point. When importing into a spreadsheet, choose an English numeric locale if needed. Sort by `time_utc` and use `source` to compare devices. Blank cells indicate missing values. Text that could begin a spreadsheet formula is prefixed with an apostrophe.

| CSV source | Recorded data |
| --- | --- |
| FTMS Treadmill, Bike, Cross or CSC | Device address and fields present in that frame. Depending on the trainer, these include speed, cadence, power and their averages, distance, incline, heart rate, energy and energy rates, elapsed and remaining time, MET, elevation gain and loss, and force. |
| `VENU3`, `BM1000C` | Every valid `heart_bpm` reading, plus `spo2_pct` and `pleth` for the oximeter. |
| `ESP8266RPMHALL`, `ESP8266_INVALID` | One row per recognized frame, including RPM, original rate, pulse count, sensor timestamp, signal fields, sender and raw text. Hall frames are also logged when only **Log VR** opens the input port. In that case they do not control speed. |
| `Simulation` | Simulated speed approximately ten times per second. |
| `UDP_OUT` | Sent `vrSpeed` and its source in `device`, including test and stop messages. |
| `VR`, `VR_INVALID` | One summary per non-empty 100 ms window for each sender IP and sensor ID. The source port is ignored. |

### VR aggregation at 10 Hz

The receiver processes every delivered datagram. The dashboard counts individual packets. Only incoming VR feedback is aggregated for CSV. The last partial interval is written when recording stops.

- `vr_packets` counts all messages in the window. `vr_invalid` counts malformed messages.
- `angle_samples` counts numeric `setAngle` values. `setAngle_mean`, `setAngle_min`, and `setAngle_max` summarize them. These statistics stay blank if the window contains no numeric angles.
- `time_utc`, `vr_sender`, `setAngle`, `timestamp`, `sensor_id`, `pulse_rate`, `total_pulses`, and `vr_raw` describe the last valid message. If none was valid, the row is marked `VR_INVALID` and retains the last invalid text.

The writer flushes approximately once a second. High-rate oximeter data can produce large files. The diagnostic history limit does not apply to CSV.

## BLE diagnostics

Select **Expand diagnostics** to give the GATT list and event log more space. **Show dashboard** restores the main view.

1. **Scan** records device addresses, RSSI, and advertising sections as type/hex pairs.
2. Select the device and choose **Connect trainer**. In the GATT list, inspect service UUIDs, characteristic UUIDs, and supported operations.
3. Use **Read** for readable characteristics and **Toggle subscription** for notifications or indications. **ON** marks an active subscription. The only configuration writes are to subscription descriptors. Devices requiring proprietary startup commands may remain silent.
4. For an unknown trainer, capture a stationary period, several known speeds, and a stop. Note the display readings and transition times.
5. Use **Export JSON** before **Clear**. The log shows up to 500 entries and limits how often BerryMed frames appear on screen. Export retains up to 50,000 entries, including raw notifications, timestamps, UUIDs, and hex data. **Clear** removes the export history too.

Diagnostic exports may identify nearby devices. Store them and CSV files in a private location.

## Build and test

Install the .NET 10 SDK on Windows. The first restore needs NuGet access for Windows SDK and runtime packages. Run the following PowerShell commands from the repository root.

~~~powershell
dotnet build FitnessBridge.slnx -c Release
dotnet run --project FitnessBridge.Tests -c Release
dotnet run --project FitnessBridge -c Release
~~~

To publish a self-contained Windows x64 executable, run

~~~powershell
dotnet publish FitnessBridge -r win-x64 -c Release --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
~~~

The tests run as a console application and throw an exception on failure. They require Windows and UDP loopback access. Synthetic BLE frames and local UDP tests cover decoding, mapping, packet formats, and CSV recording. Verify physical devices, the VR receiver, and calibration in your own setup. The original `example_app` is outside the solution and the source distribution.

### Settings and extensions

On normal exit, FitnessBridge saves the UDP destination and input port, mapping ranges, wheel circumference, and reconnect preference in `%LOCALAPPDATA%\FitnessBridge\settings.json`. Saved values override the defaults. Start UDP transmission, Hall mode, and CSV recording manually each session.

To add a trainer protocol, implement `IFitnessProtocolDecoder` in [Protocols.cs](FitnessBridge/Protocols.cs) and register the service and characteristic UUID pair in `Protocols.Create`. Return a `Telemetry` object with speed in km/h, use `Speed = null` for a frame without speed, and return `null` for malformed frames. Add representative packets and boundary cases to [FitnessBridge.Tests](FitnessBridge.Tests/Program.cs). Unknown UUIDs remain available for diagnostics.

## AI-assisted development

Michal Krumnikl defined the requirements, supplied working reference implementations, and tested the hardware integration with real devices. He used GPT 6.3 Astra to help design the architecture and user interface, write and revise code, develop automated tests, and prepare the documentation.

The test badge reports the 100 automated checks that passed for [v1.0.0](https://github.com/MKrumnikl/FitnessBridge/releases/tag/v1.0.0). It is a release snapshot, not a live build status.

## Author and license

Copyright © Michal Krumnikl ([michal.krumnikl@vsb.cz](mailto:michal.krumnikl@vsb.cz)). Created with the help of GPT 6.3 Astra.

FitnessBridge and its tests are licensed under the GNU General Public License, version 3 or later (`GPL-3.0-or-later`), without warranty. See [LICENSE](LICENSE) for the full text. When distributing the executable, provide the corresponding source in accordance with section 6 of the GPL. See **About** and [third-party notices](FitnessBridge/Licenses/) for bundled component licenses.
