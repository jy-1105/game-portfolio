// カップ型コントローラーのファームウェア（ATOM Matrix・hapStak）。
// 手元の加速度と角速度をUnityへ送り、ゲーム内の出来事を振動とLEDで手元に返す。

// Unityから受け取るUDPコマンド
//   VIB,周波数,強さ,時間           成功・失敗などの合図。震えや水流より優先する。
//   VIBL,層,周波数,強さ,時間[,上限]  層1は手の震え、層2は水流。時間はミリ秒、周波数はHz。
//   LED,WARN / LED,FAIL / LED,OK / LED,OFF  警告・失敗・成功の表示と、接続表示への復帰。
//   TEST                          動作確認用の振動。

#include <M5Unified.h>
#include <Adafruit_NeoPixel.h>
#include <WiFi.h>
#include <WiFiUdp.h>
#include <math.h>
#include <string.h>

const char* WIFI_SSID = "YOUR_WIFI_SSID";
// 実機に書き込む前に、Wi-Fiの接続情報とUnityを動かすPCのアドレスを設定する。
const char* WIFI_PASSWORD = "YOUR_WIFI_PASSWORD";

IPAddress UNITY_IP(192, 0, 2, 1);
// Unityを実行するPCのIPv4アドレス。

// ATOMからUnityへIMUデータを送る宛先ポート。
constexpr uint16_t UNITY_IMU_PORT = 5005;

// Unityから振動・LEDのコマンドを受信する。
constexpr uint16_t ATOM_HAPTIC_PORT = 5006;

// IMU送信用ソケットのローカルポート。
constexpr uint16_t ATOM_IMU_LOCAL_PORT = 5007;

WiFiUDP imuUdp;
WiFiUDP hapticUdp;

// hapStakの出力設定
constexpr int HAPSTAK_DATA_PIN = 22;
constexpr int HAPSTAK_BCK_PIN = 19;
constexpr int HAPSTAK_LRCK_PIN = 33;

// 振動の強さが1のときに使用するマスター音量。
constexpr uint8_t MAX_HAPTIC_VOLUME = 180;

// 振動の仮想チャンネル
constexpr uint8_t EVENT_CHANNEL = 0;   // VIB（イベント）
constexpr uint8_t TREMOR_CHANNEL = 1;  // VIBL 層1（手の震え）
constexpr uint8_t FLOW_CHANNEL = 2;    // VIBL 層2（水の流れ）
constexpr uint8_t FULL_CHANNEL_VOLUME = 255;

// IMUデータを20ms間隔（目安50Hz）で送信する。
constexpr unsigned long IMU_SEND_INTERVAL_MS = 20;
constexpr unsigned long WIFI_RECONNECT_MS = 5000;
constexpr unsigned long LED_CHANGE_MS = 500;

bool imuReady = false;
bool speakerReady = false;
bool wifiReady = false;
bool imuUdpReady = false;
bool hapticUdpReady = false;

unsigned long lastImuSendTime = 0;
unsigned long lastReconnectTime = 0;
unsigned long lastLedTime = 0;
unsigned long lastStatusTime = 0;

bool ledBluePhase = false;

// 接続状態は中央の1灯、ゲーム中の合図は5×5の全面を使う。
constexpr uint8_t MATRIX_PIN = 27;
constexpr uint8_t MATRIX_COUNT = 25;
constexpr uint8_t MATRIX_BRIGHTNESS = 16;
constexpr uint32_t WARN_HALF_PERIOD_MS = 350;
constexpr uint32_t WARN_LEASE_MS = 1100;
constexpr uint32_t RESULT_HOLD_MS = 850;

Adafruit_NeoPixel matrix(MATRIX_COUNT, MATRIX_PIN, NEO_GRB + NEO_KHZ800);
enum class ChallengeLed
{
    Idle,
    Warning,
    Failed,
    Success
};
ChallengeLed challengeLed = ChallengeLed::Idle;
uint32_t cueStartedMs = 0;
uint32_t lastWarnMs = 0;

// 層の振動の状態（添字1 = 手の震え、2 = 水の流れ）
struct HapticLayer
{
    bool active;
    float strength;
    unsigned long endTime;
};

HapticLayer layers[3] = {};
float layerCap = 1.0f;
unsigned long eventEndTime = 0;
bool eventPlaying = false;

// 色も表示範囲も同じなら、LEDへの再送を省く。
void drawMatrix(uint32_t color, bool statusOnly)
{
    static uint32_t previousColor = 0xffffffffUL;
    static bool previousStatusOnly = false;
    if (color == previousColor && statusOnly == previousStatusOnly)
    {
        return;
    }

    previousColor = color;
    previousStatusOnly = statusOnly;

    if (statusOnly)
    {
        matrix.clear();
        matrix.setPixelColor(MATRIX_COUNT / 2, color);
    }
    else
    {
        matrix.fill(color);
    }
    matrix.show();
}

void expireChallengeLed(uint32_t now)
{
    // 経過時間で比較するため millis() の折り返しをまたいでも期限は変わらない。
    if (challengeLed == ChallengeLed::Warning && now - lastWarnMs >= WARN_LEASE_MS)
    {
        challengeLed = ChallengeLed::Idle;
    }
    if ((challengeLed == ChallengeLed::Failed || challengeLed == ChallengeLed::Success) &&
        now - cueStartedMs >= RESULT_HOLD_MS)
    {
        challengeLed = ChallengeLed::Idle;
    }
}

void handleLedCommand(const char* command)
{
    uint32_t now = millis();
    expireChallengeLed(now);

    if (strcmp(command, "LED,OFF") == 0)
    {
        challengeLed = ChallengeLed::Idle;
        return;
    }

    if (strcmp(command, "LED,WARN") == 0)
    {
        // 結果を表示している間は後着の警告を捨てる。警告を再受信しても点滅周期は維持する。
        if (challengeLed == ChallengeLed::Failed || challengeLed == ChallengeLed::Success)
        {
            return;
        }

        if (challengeLed != ChallengeLed::Warning)
        {
            cueStartedMs = now;
        }

        lastWarnMs = now;
        challengeLed = ChallengeLed::Warning;
        return;
    }

    ChallengeLed next;
    if (strcmp(command, "LED,OK") == 0)
    {
        next = ChallengeLed::Success;
    }
    else if (strcmp(command, "LED,FAIL") == 0)
    {
        next = ChallengeLed::Failed;
    }
    else
    {
        return;
    }

    // 同じ結果の再送で表示時間が延びないよう、状態が変わったときだけ開始時刻を更新する。
    if (next != challengeLed)
    {
        challengeLed = next;
        cueStartedMs = now;
    }
}

void updateStatusLed()
{
    uint32_t now = millis();
    expireChallengeLed(now);

    if (!wifiReady || !imuUdpReady || !hapticUdpReady)
    {
        challengeLed = ChallengeLed::Idle;
    }

    if (challengeLed != ChallengeLed::Idle)
    {
        uint32_t color = 0; // 警告点滅の消灯期間
        if (challengeLed == ChallengeLed::Warning)
        {
            if (((now - cueStartedMs) / WARN_HALF_PERIOD_MS) % 2 == 0)
            {
                color = matrix.Color(255, 96, 0);
            }
        }
        else if (challengeLed == ChallengeLed::Failed)
        {
            color = matrix.Color(255, 0, 0);
        }
        else
        {
            color = matrix.Color(0, 0, 255);
        }

        drawMatrix(color, false);
        return;
    }

    uint32_t statusColor;
    if (!speakerReady)
    {
        statusColor = matrix.Color(255, 0, 255);
    }
    else if (!imuReady)
    {
        statusColor = matrix.Color(255, 255, 0);
    }
    else if (!wifiReady)
    {
        statusColor = matrix.Color(255, 0, 0);
    }
    else if (!imuUdpReady || !hapticUdpReady)
    {
        statusColor = matrix.Color(255, 96, 0);
    }
    else
    {
        if (now - lastLedTime >= LED_CHANGE_MS)
        {
            lastLedTime = now;
            ledBluePhase = !ledBluePhase;
        }
        statusColor = ledBluePhase ? matrix.Color(0, 0, 255) : matrix.Color(0, 255, 0);
    }

    drawMatrix(statusColor, true);
}

// M5UnifiedのSpeaker機能でhapStakを初期化する。
bool initializeHapStak()
{
    M5.Speaker.end();

    auto speakerConfig = M5.Speaker.config();
    speakerConfig.pin_data_out = HAPSTAK_DATA_PIN;
    speakerConfig.pin_bck = HAPSTAK_BCK_PIN;
    speakerConfig.pin_ws = HAPSTAK_LRCK_PIN;
    speakerConfig.sample_rate = 44100;
    speakerConfig.stereo = false;
    speakerConfig.dma_buf_len = 256;
    speakerConfig.dma_buf_count = 6;
    speakerConfig.i2s_port = I2S_NUM_0;
    M5.Speaker.config(speakerConfig);

    if (!M5.Speaker.begin())
    {
        Serial.println("ERROR: hapStak Speaker.begin failed");
        return false;
    }

    M5.Speaker.setVolume(40);
    M5.Speaker.setAllChannelVolume(FULL_CHANNEL_VOLUME);
    Serial.println("hapStak speaker ready");

    return true;
}

void constrainTone(float& frequencyHz, uint32_t& durationMs)
{
    frequencyHz = constrain(frequencyHz, 20.0f, 500.0f);
    durationMs = constrain(durationMs, 20UL, 1000UL);
}

void stopLayers()
{
    for (uint8_t i = 1; i <= 2; ++i)
    {
        layers[i].active = false;
        layers[i].strength = 0.0f;
    }

    M5.Speaker.stop(TREMOR_CHANNEL);
    M5.Speaker.stop(FLOW_CHANNEL);
}

// 手の震えと水流は別チャンネルで鳴らし、同じ振動子へ出力する。
void applyLayerMix()
{
    unsigned long now = millis();

    for (uint8_t i = 1; i <= 2; ++i)
    {
        if (layers[i].active && (long)(now - layers[i].endTime) >= 0)
        {
            layers[i].active = false;
        }
    }

    float tremor = layers[1].active ? layers[1].strength : 0.0f;
    float flow = layers[2].active ? layers[2].strength : 0.0f;

    if (tremor <= 0.0f && flow <= 0.0f)
    {
        return;
    }

    float cap = constrain(layerCap, 0.0f, 1.0f);
    if (cap <= 0.0f)
    {
        M5.Speaker.setVolume(0);
        return;
    }

    // 震えと水流が重なって上限を超えたら、強さの比を保ったまま両方を弱める。
    float norm = sqrtf(tremor * tremor + flow * flow);
    float scale = norm > cap ? cap / norm : 1.0f;

    M5.Speaker.setVolume(static_cast<uint8_t>(lroundf(cap * MAX_HAPTIC_VOLUME)));
    M5.Speaker.setChannelVolume(
        TREMOR_CHANNEL,
        static_cast<uint8_t>(lroundf(constrain(
            FULL_CHANNEL_VOLUME * scale * tremor / cap, 0.0f, 255.0f))));
    M5.Speaker.setChannelVolume(
        FLOW_CHANNEL,
        static_cast<uint8_t>(lroundf(constrain(
            FULL_CHANNEL_VOLUME * scale * flow / cap, 0.0f, 255.0f))));
}

bool playVibration(float frequencyHz, float strength, uint32_t durationMs)
{
    if (!speakerReady)
    {
        Serial.println("ERROR: hapStak unavailable");
        return false;
    }

    constrainTone(frequencyHz, durationMs);
    strength = constrain(strength, 0.0f, 1.0f);

    // 成功や失敗の合図が震えや水流に埋もれないよう、両方のチャンネルを止める。
    stopLayers();

    uint8_t volume = static_cast<uint8_t>(strength * MAX_HAPTIC_VOLUME);
    M5.Speaker.setChannelVolume(EVENT_CHANNEL, FULL_CHANNEL_VOLUME);
    M5.Speaker.setVolume(volume);

    bool accepted = M5.Speaker.tone(frequencyHz, durationMs, EVENT_CHANNEL, true);
    if (accepted)
    {
        eventPlaying = true;
        eventEndTime = millis() + durationMs;

        Serial.printf("Vibration: %.1f Hz / %.2f / %lu ms / volume %u\n",
                      frequencyHz, strength, static_cast<unsigned long>(durationMs), volume);
    }
    else
    {
        Serial.println("ERROR: vibration request failed");
    }

    return accepted;
}

// 成功・失敗などの合図が終わるまでは、連続的な震えや水流で上書きしない。
bool playLayer(int layer, float frequencyHz, float strength, uint32_t durationMs, float cap)
{
    if (!speakerReady || layer < 1 || layer > 2)
    {
        return false;
    }

    if (eventPlaying)
    {
        return false;
    }

    constrainTone(frequencyHz, durationMs);
    layerCap = constrain(cap, 0.0f, 1.0f);
    layers[layer].strength = constrain(strength, 0.0f, layerCap);
    layers[layer].endTime = millis() + durationMs;
    layers[layer].active = true;

    // 鳴り始めの強さも上限に収まるよう、先に各チャンネルの音量を更新する。
    applyLayerMix();

    return M5.Speaker.tone(frequencyHz, durationMs, layer == 1 ? TREMOR_CHANNEL : FLOW_CHANNEL, true);
}

void updateHapticMix()
{
    if (eventPlaying && (long)(millis() - eventEndTime) >= 0)
    {
        eventPlaying = false;
    }

    bool expired = false;
    unsigned long now = millis();

    for (uint8_t i = 1; i <= 2; ++i)
    {
        if (layers[i].active && (long)(now - layers[i].endTime) >= 0)
        {
            expired = true;
        }
    }

    // 片方の層が終わったら、残った層を単独の強さに戻す。
    if (expired)
    {
        applyLayerMix();
    }
}

// 起動時・ボタン操作・TEST命令で使用する確認用の振動。
void playTestVibration()
{
    playVibration(150.0f, 0.22f, 250);
}

// 振動とLEDで同じ受信ポートを使うため、先頭のコマンド名で処理を振り分ける。
void handleHapticCommand(char* command)
{
    command[strcspn(command, "\r\n")] = '\0';

    if (strncmp(command, "LED,", 4) == 0)
    {
        handleLedCommand(command);
        return;
    }

    if (strcmp(command, "TEST") == 0)
    {
        playTestVibration();
        return;
    }

    float frequencyHz = 0.0f;
    float strength = 0.0f;
    unsigned long durationMs = 0;

    if (strncmp(command, "VIBL,", 5) == 0)
    {
        int layer = 0;
        // VIBLの5番目の値は任意。省略時の上限は1.0。
        float cap = 1.0f;

        int parsed = sscanf(command, "VIBL,%d,%f,%f,%lu,%f",
                            &layer, &frequencyHz, &strength, &durationMs, &cap);
        if (parsed < 4)
        {
            Serial.println("ERROR: invalid layered haptic command");
            return;
        }

        playLayer(layer, frequencyHz, strength, static_cast<uint32_t>(durationMs),
                  parsed >= 5 ? cap : 1.0f);
        return;
    }

    Serial.print("Received haptic: ");
    Serial.println(command);

    int parsed = sscanf(command, "VIB,%f,%f,%lu", &frequencyHz, &strength, &durationMs);
    if (parsed != 3)
    {
        Serial.println("ERROR: invalid haptic command");
        return;
    }

    playVibration(frequencyHz, strength, static_cast<uint32_t>(durationMs));
}

void receiveHapticCommand()
{
    if (!hapticUdpReady)
    {
        return;
    }

    // 震えと水流の指示を同じ周期に処理できるよう、1回で最大8パケットを読む。
    for (int i = 0; i < 8; ++i)
    {
        int packetSize = hapticUdp.parsePacket();
        if (packetSize <= 0)
        {
            return;
        }

        char command[96];
        int length = hapticUdp.read(command, sizeof(command) - 1);
        if (length <= 0)
        {
            continue;
        }

        command[length] = '\0';
        handleHapticCommand(command);
    }
}

// 加速度・角速度を取得し、UnityへUDPで送信する。
void sendImuData()
{
    if (!wifiReady || !imuReady || !imuUdpReady)
    {
        return;
    }

    if (millis() - lastImuSendTime < IMU_SEND_INTERVAL_MS)
    {
        return;
    }

    lastImuSendTime = millis();

    float ax, ay, az;
    float gx, gy, gz;

    M5.Imu.getAccel(&ax, &ay, &az);
    M5.Imu.getGyro(&gx, &gy, &gz);

    char message[128];
    // 先頭6項目は加速度と角速度。末尾のLED1で、UnityにLED表示への対応を知らせる。
    snprintf(message, sizeof(message), "%.3f,%.3f,%.3f,%.3f,%.3f,%.3f,LED1",
             ax, ay, az, gx, gy, gz);

    if (!imuUdp.beginPacket(UNITY_IP, UNITY_IMU_PORT))
    {
        Serial.println("ERROR: IMU UDP beginPacket failed");
        return;
    }

    imuUdp.write(reinterpret_cast<const uint8_t*>(message), strlen(message));

    if (!imuUdp.endPacket())
    {
        Serial.println("ERROR: IMU UDP endPacket failed");
    }
}

void startWiFi()
{
    Serial.print("Connecting to Wi-Fi: ");
    Serial.println(WIFI_SSID);
    WiFi.mode(WIFI_STA);
    WiFi.setSleep(false);
    WiFi.begin(WIFI_SSID, WIFI_PASSWORD);
}

// Wi-Fiの接続状態に応じてUDPソケットと再接続を管理する。
void updateNetwork()
{
    if (WiFi.status() == WL_CONNECTED)
    {
        if (!wifiReady)
        {
            wifiReady = true;

            Serial.println();
            Serial.println("Wi-Fi connected");
            Serial.print("ATOM IP: ");
            Serial.println(WiFi.localIP());
            Serial.print("Unity IP: ");
            Serial.println(UNITY_IP);
            Serial.print("Unity IMU port: ");
            Serial.println(UNITY_IMU_PORT);
        }

        if (!imuUdpReady)
        {
            if (imuUdp.begin(ATOM_IMU_LOCAL_PORT))
            {
                imuUdpReady = true;

                Serial.print("IMU UDP ready. Local port: ");
                Serial.println(ATOM_IMU_LOCAL_PORT);
            }
            else
            {
                Serial.println("ERROR: IMU UDP initialization failed");
            }
        }

        if (!hapticUdpReady)
        {
            if (hapticUdp.begin(ATOM_HAPTIC_PORT))
            {
                hapticUdpReady = true;

                Serial.print("Haptic UDP listening: ");
                Serial.println(ATOM_HAPTIC_PORT);
            }
            else
            {
                Serial.println("ERROR: Haptic UDP initialization failed");
            }
        }

        return;
    }

    // 切断時は接続状態を解除し、両方のUDPソケットを閉じる。
    if (wifiReady || imuUdpReady || hapticUdpReady)
    {
        wifiReady = false;
        imuUdpReady = false;
        hapticUdpReady = false;

        imuUdp.stop();
        hapticUdp.stop();

        Serial.println("Wi-Fi disconnected");

        challengeLed = ChallengeLed::Idle;
    }

    if (millis() - lastReconnectTime >= WIFI_RECONNECT_MS)
    {
        lastReconnectTime = millis();

        Serial.println("Retrying Wi-Fi...");
        WiFi.disconnect();
        WiFi.begin(WIFI_SSID, WIFI_PASSWORD);
    }
}

// 1秒ごとに初期化・接続・再生状態をシリアル出力する。
void printStatus()
{
    if (millis() - lastStatusTime < 1000)
    {
        return;
    }

    lastStatusTime = millis();

    Serial.printf(
        "IMU:%s / WiFi:%s / IMUUDP:%s / HapticUDP:%s / Speaker:%s / Playing:%s / Tremor:%.2f / Flow:%.2f\n",
        imuReady ? "OK" : "ERROR",
        wifiReady ? "OK" : "WAIT",
        imuUdpReady ? "OK" : "WAIT",
        hapticUdpReady ? "OK" : "WAIT",
        speakerReady ? "OK" : "ERROR",
        M5.Speaker.isPlaying() ? "YES" : "NO",
        layers[1].active ? layers[1].strength : 0.0f,
        layers[2].active ? layers[2].strength : 0.0f);
}

void setup()
{
    Serial.begin(115200);
    delay(1500);

    Serial.println();
    Serial.println("ATOM Unity Bidirectional Bridge (layered haptics) + challenge LEDs (LED1)");

    auto config = M5.config();
    config.internal_imu = true;

    // hapStakの出力はinitializeHapStak()で個別に設定する。
    config.internal_spk = false;
    config.internal_mic = false;
    M5.begin(config);

    matrix.begin();
    matrix.setBrightness(MATRIX_BRIGHTNESS);
    drawMatrix(matrix.Color(255, 0, 0), true);

    Serial.println("LED initialized");

    imuReady = M5.Imu.isEnabled();
    if (imuReady)
    {
        Serial.println("IMU ready");
    }
    else
    {
        Serial.println("ERROR: IMU unavailable");
    }

    speakerReady = initializeHapStak();
    startWiFi();

    delay(1000);
    if (speakerReady)
    {
        playTestVibration();
    }

    Serial.println("Setup complete");
    Serial.println("ATOM button = test vibration");
}

void loop()
{
    M5.update();
    updateNetwork();
    sendImuData();
    receiveHapticCommand();
    updateHapticMix();
    updateStatusLed();

    if (M5.BtnA.wasPressed())
    {
        playTestVibration();
    }

    printStatus();
    delay(1);
}
