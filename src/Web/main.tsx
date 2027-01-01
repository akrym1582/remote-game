import { useState, useRef, useEffect, type PointerEvent } from "react";
import { createRoot } from "react-dom/client";
import {
  Activity,
  ArrowRight,
  Bookmark,
  ChevronDown,
  Gamepad2,
  Globe,
  KeyRound,
  Maximize,
  Monitor,
  Power,
  Settings2,
  ShieldCheck,
  Trash2,
  X,
} from "lucide-react";
import { defaults, presets, valid, candidates, endpoint, type Settings } from "./model";
import { sticks } from "./input";
import { Stream, post, Denied, IceUnavailable, WorkerLost, type Stats } from "./stream";
import "./style.css";

function load<T>(name: string, initial: T): T {
  try {
    return JSON.parse(localStorage.getItem("rg.1." + name) ?? "null") ?? initial;
  } catch {
    return initial;
  }
}
function save(name: string, value: unknown) {
  localStorage.setItem("rg.1." + name, JSON.stringify(value));
}
function Pad({ arm, button }: { arm: () => void; button: (i: number, down: boolean) => void }) {
  function stick(i: number, e: PointerEvent<HTMLButtonElement>) {
    if (!e.currentTarget.hasPointerCapture(e.pointerId)) return;
    const r = e.currentTarget.getBoundingClientRect();
    sticks[i] = (2 * (e.clientX - r.x)) / r.width - 1;
    sticks[i + 1] = (2 * (e.clientY - r.y)) / r.height - 1;
  }
  return (
    <div className="pad">
      {[0, 1].map((side) => (
        <section key={side}>
          {[
            "A",
            "B",
            "X",
            "Y",
            "LB",
            "RB",
            "LT",
            "RT",
            "Select",
            "Start",
            "L3",
            "R3",
            "↑",
            "↓",
            "←",
            "→",
          ].map(
            (name, i) =>
              (i < 4 ? 1 : i >= 12 ? 0 : i % 2) === side && (
                <button
                  key={name}
                  onPointerDown={(e) => {
                    arm();
                    e.currentTarget.setPointerCapture(e.pointerId);
                    button(i, true);
                  }}
                  onLostPointerCapture={() => button(i, false)}
                >
                  {name}
                </button>
              ),
          )}
          <button
            className="stick"
            onPointerDown={(e) => {
              arm();
              e.currentTarget.setPointerCapture(e.pointerId);
              stick(side * 2, e);
            }}
            onPointerMove={(e) => stick(side * 2, e)}
            onLostPointerCapture={() => {
              sticks[side * 2] = sticks[side * 2 + 1] = 0;
            }}
          >
            {side ? "R" : "L"}
          </button>
        </section>
      ))}
    </div>
  );
}
function Config({
  s,
  set,
  apply,
  close,
}: {
  s: Settings;
  set: (s: Settings) => void;
  apply: () => void;
  close: () => void;
}) {
  function field(
    k: keyof Settings,
    label: string,
    items?: (string | number)[],
    min = 0,
    max = 100,
    step = 1,
  ) {
    const val = s[k],
      change = (v: unknown) => set({ ...s, [k]: v });
    return (
      <label key={k}>
        {label}
        {items ? (
          <select
            value={String(val)}
            onChange={(e) => change(typeof val === "number" ? +e.target.value : e.target.value)}
          >
            {items.map((i) => (
              <option key={i} value={i}>
                {(
                  {
                    RTC: "WebRTC",
                    WSS: "WebSocket",
                    H265: "HEVC",
                    H264: "H.264",
                    contain: "全体を表示",
                    cover: "拡大",
                  } as Record<string, string>
                )[i] ?? i}
              </option>
            ))}
          </select>
        ) : typeof val === "boolean" ? (
          <input type="checkbox" checked={val} onChange={(e) => change(e.target.checked)} />
        ) : (
          <input
            value={val}
            type={typeof val === "number" ? "number" : "text"}
            min={min}
            max={max}
            step={step}
            onChange={(e) => change(typeof val === "number" ? +e.target.value : e.target.value)}
          />
        )}
      </label>
    );
  }
  return (
    <div className="shade">
      <aside>
        <header>
          <h2>配信設定</h2>
          <button onClick={close}>
            <X />
          </button>
        </header>
        <div className="choices">
          {Object.entries(presets).map(([name, p]) => (
            <button
              key={name}
              className={
                Object.entries(p).every(([k, v]) => s[k as keyof Settings] === v) ? "selected" : ""
              }
              onClick={() => set({ ...s, ...p })}
            >
              {name}
            </button>
          ))}
        </div>
        <h3>映像と帯域</h3>
        {field("display", "画面番号", undefined, 0, 7)}
        {field("height", "解像度 (p)", [540, 720, 1080])}
        {field("fps", "FPS", [30, 60, 90, 120])}
        {field("codec", "コーデック", ["自動", "AV1", "H265", "H264"])}
        {field("mode", "通信方式", ["自動", "RTC", "WSS"])}
        {s.mode === "自動" && (
          <p className="hint">
            WebRTC の直接接続・TURN 中継を確認し、接続できない場合は WSS に切り替えます。
          </p>
        )}
        {field("auto", "帯域の自動調整")}
        {s.auto && field("adaptiveResolution", "混雑時に解像度を下げる")}
        {field("min", "最小 Mbps", undefined, 2, 30)}
        {field("target", "目標 Mbps", undefined, 2, 30)}
        {field("max", "最大 Mbps", undefined, 2, 30)}
        <p>
          {valid(s)
            ? "目標値で約 " + (s.target * 0.45).toFixed(2) + " GB / 時（映像のみ）"
            : "2 ≤ 最小 ≤ 目標 ≤ 最大 ≤ 30"}
        </p>
        {field("renderer", "WSS 描画", [
          "自動",
          "WebGL2",
          "Canvas2D",
          "Worker",
          "WebGPU",
          "負荷に応じて切替",
        ])}
        {s.mode !== "RTC" && !s.stable && s.renderer === "自動" && (
          <p className="hint">Worker Canvas2D で映像の受信・復号・描画を行います。</p>
        )}
        {field("fit", "画面表示", ["contain", "cover"])}
        {field("stable", "安定性優先")}
        {field("retry", "再接続")}
        {field("timeout", "映像待機 (秒)", undefined, 5, 60)}
        <h3>音声と操作</h3>
        {field("audio", "音声受信")}
        {field("volume", "音量 (%)")}
        {field("touch", "タッチ操作")}
        {field("pad", "物理ゲームパッド")}
        {field("mapping", "ボタン番号順")}
        {field("scale", "スティック感度", undefined, 0.1, 3, 0.1)}
        {field("dead", "デッドゾーン", undefined, 0, 0.9, 0.01)}
        {field("relative", "相対マウス")}
        {field("sensitivity", "マウス感度", undefined, 0.1, 4, 0.1)}
        <p>汎用 HID 使用。XInput 専用ゲームは非対応の場合があります。</p>
        <footer>
          <button onClick={() => set(defaults)}>初期化</button>
          <button
            className="primary"
            disabled={
              !valid(s) || s.volume < 0 || s.volume > 100 || s.timeout < 5 || s.timeout > 60
            }
            onClick={apply}
          >
            設定を適用
          </button>
        </footer>
      </aside>
    </div>
  );
}
function Summary({ stats }: { stats: Stats }) {
  const value = (n: unknown, unit = "ms") =>
    typeof n === "number" && Number.isFinite(n) ? n.toFixed(1) + " " + unit : "N/A";
  const metric = (name: string, unit: string) => value(stats[name], unit);
  const rtc = stats.mode === "RTC";
  return (
    <>
      <h3>
        {rtc ? "WebRTC" : "WebSocket"}　{String(stats.codec)}　{String(stats.height)}p
      </h3>
      <div className="metrics">
        {[
          ["描画", metric("renderFPS", "fps")],
          ["受信", metric("receiveMbps", "Mbps")],
          ["往復 RTT", metric("rtt", "ms")],
          ["取得 P95", value(stats.hostMs?.grab?.P95)],
          ["圧縮 P95", value(stats.hostMs?.encode?.P95)],
          ["送信 P95", value(stats.hostMs?.send?.P95)],
          rtc ? ["復号（区間平均）", value(stats.decode)] : ["復号 P95", value(stats.decodeP95Ms)],
          rtc
            ? ["受信バッファー", value(stats.jitterBufferMs)]
            : ["描画 P95", value(stats.drawP95Ms)],
          ["音声待ち", value(stats.audioQueueMs)],
          ["通信量の目安", metric("GBhour", "GB/時")],
        ].map(([k, v]) => (
          <div key={k}>
            <p>{k}</p>
            <b>{v}</b>
          </div>
        ))}
      </div>
      <p>
        {String(stats.renderer ?? "N/A")} ・ {String(stats.audio ?? "OFF")} ・{" "}
        {String(stats.route ?? "N/A")}
      </p>
      <p>各処理の時間です。入力から画面表示までの合計時間は別途測定が必要です。</p>
    </>
  );
}
function waitForNetwork(delay: number) {
  return new Promise<void>((resolve) => {
    function finish() {
      clearTimeout(timer);
      window.removeEventListener("online", finish);
      resolve();
    }
    const timer = window.setTimeout(finish, navigator.onLine ? delay : 25000);
    window.addEventListener("online", finish);
  });
}

function App() {
  const [hosts, setHosts] = useState<Record<string, string>>(() => load("hosts", {}));
  const [url, setUrl] = useState(location.origin),
    [name, setName] = useState(hosts[location.origin] ?? "");
  const [draft, setDraft] = useState<Settings>(() => ({ ...defaults, ...load("settings", {}) }));
  const [settings, setSettings] = useState(draft);
  const [panel, setPanel] = useState(false),
    [show, setShow] = useState(false),
    [online, setOnline] = useState(false),
    [busy, setBusy] = useState(false);
  const [status, setStatus] = useState(""),
    [stats, setStats] = useState<Stats>({});
  // Preserve the full one-second snapshot for the panel without reconciling
  // the entire player every second when only the input button is visible.
  const latestStats = useRef<Stats>({});
  const showStats = useRef(false);
  showStats.current = show;
  function updateStats(next: Stats) {
    latestStats.current = next;
    setStats((old) => (showStats.current || old.armed !== next.armed ? next : old));
  }
  const screen = useRef<HTMLDivElement>(null),
    pass = useRef<HTMLInputElement>(null);
  const session = useRef<Stream | null>(null),
    ice = useRef<RTCIceServer[]>([]),
    linuxHost = useRef(false),
    linuxRtc = useRef(false),
    linuxPad = useRef(false),
    wayland = useRef(false),
    linuxAudio = useRef(false),
    context = useRef<AudioContext | undefined>(undefined),
    epoch = useRef(0);
  const dest = endpoint(url),
    local = dest === location.origin;
  const editing = useRef("");
  function update(remove = false) {
    const next = { ...hosts };
    delete next[editing.current || dest];
    if (!remove) {
      next[dest] = name.trim() || new URL(dest).host;
      editing.current = "";
    } else {
      editing.current = "";
      setName("");
      setUrl(location.origin);
    }
    setHosts(next);
    save("hosts", next);
  }
  function stop(reason = "") {
    ++epoch.current;
    session.current?.close();
    session.current = null;
    void context.current?.close();
    context.current = undefined;
    setOnline(false);
    setBusy(false);
    setStatus(reason);
    latestStats.current = {};
    setStats({});
    setShow(false);
    setPanel(false);
    void post("logout").catch(() => {});
  }
  useEffect(() => {
    window.addEventListener("pagehide", () => {
      ++epoch.current;
      session.current?.close();
      navigator.sendBeacon("/api/logout");
    });
  }, []);
  async function connect(s: Settings, rollback?: Settings) {
    const id = ++epoch.current;
    session.current?.close();
    setBusy(true);
    const delays = [250, 500, 1000, 2000, 4000, 4000];
    let failures = 0;
    let reason = "",
      played = false;
    const choices = linuxHost.current
      ? candidates({
          ...s,
          mode: linuxRtc.current ? s.mode : "WSS",
          codec: "H264",
          display: 0,
          pad: linuxPad.current && s.pad,
          audio: s.audio && linuxAudio.current,
        })
      : candidates(s);
    const initial = [...choices];
    const autoTransport = s.mode === "自動";
    if (s.retry) choices.push(...choices.slice(-1));
    while (choices.length) {
      const option = choices.shift()!;
      let wasPlaying = false;
      if (epoch.current !== id) return;
      setStatus(reason + "  " + option.mode + " / " + option.codec + " 接続中");
      const err = await new Promise<Error>((resolve) => {
        const stream = new Stream(screen.current!, option, updateStats, resolve, () => {
          if (epoch.current !== id) return;
          played = true;
          wasPlaying = true;
          setBusy(false);
          setStatus("");
          setSettings(s);
          save("settings", s);
        });
        session.current = stream;
        stream.start(ice.current, context.current, wayland.current, autoTransport).catch(resolve);
      });
      if (epoch.current !== id) return;
      session.current?.close();
      setBusy(true);
      reason = option.mode + " " + option.codec + " ・ " + err.message;
      if (err instanceof WorkerLost && option.renderer !== "Canvas2D") {
        choices.unshift({ ...option, renderer: "Canvas2D" });
        continue;
      }
      if (err instanceof Denied || (wasPlaying && !s.retry)) {
        stop(reason);
        return;
      }

      if (autoTransport && err instanceof IceUnavailable) {
        // Changing codecs cannot fix an unavailable ICE route.
        const fallback = initial.filter((profile) => profile.mode === "WSS");
        const sameCodec = fallback.find((profile) => profile.codec === option.codec);
        choices.splice(
          0,
          choices.length,
          ...(sameCodec ? [sameCodec, ...fallback.filter((x) => x !== sameCodec)] : fallback),
        );
        if (choices.length && !played) continue;
      }
      if (played) {
        if (wasPlaying && session.current?.stablePlayback) failures = 0;
        if (failures >= delays.length) break;
        if (wasPlaying && !(autoTransport && err instanceof IceUnavailable && choices.length)) {
          // Retry the actual working profile first, then try the other transport.
          const alternatives = initial.filter(
            (x) => x.mode !== option.mode && x.codec === option.codec,
          );
          choices.splice(0, choices.length, option, ...alternatives);
        }
        if (!choices.length) choices.push(option);
        const delay = delays[failures++];
        setStatus(reason + " ／ 再接続待ち " + failures + "/" + delays.length);
        await waitForNetwork(delay);
        if (epoch.current !== id) return;
        if (!navigator.onLine) {
          stop("ネットワーク接続を確認して再度ログインしてください");
          return;
        }
        continue;
      }
      if (choices.length) await new Promise((resolve) => setTimeout(resolve, 750));
    }
    if (id !== epoch.current) return;
    if (rollback && !played) {
      setDraft(rollback);
      void connect(rollback);
      return;
    }
    stop(reason + " ／ 設定・画面・GPU を確認してください");
  }
  async function login() {
    if (!dest) return;
    if (!local) {
      location.assign(dest);
      return;
    }
    setBusy(true);
    setStatus("認証中");
    const pwd = pass.current!.value;
    pass.current!.value = "";
    try {
      if (window.AudioContext) {
        context.current = new AudioContext({
          sampleRate: 48000,
          latencyHint: settings.stable ? "balanced" : "interactive",
        });
        void context.current.resume();
      }
      const response = await post("login", { password: pwd });
      ice.current = response.ice;
      linuxHost.current = response.linuxHost === true;
      linuxRtc.current = response.linuxRtc === true;
      linuxPad.current = response.linuxPad === true;
      wayland.current = response.wayland === true;
      linuxAudio.current = response.linuxAudio === true;
      setOnline(true);
      void connect(settings);
    } catch (e) {
      void context.current?.close();
      setBusy(false);
      setStatus(
        e instanceof Denied ? e.message : "到達できません。URL と TLS 証明書を確認してください",
      );
    }
  }
  const config = () => {
    session.current?.input?.release();
    setDraft(settings);
    setPanel(true);
  };
  return (
    <main>
      <div
        className="screen"
        ref={screen}
        style={{ display: online ? "block" : "none", "--fit": settings.fit } as React.CSSProperties}
      />
      {online ? (
        <>
          <nav>
            <button title="入力を開始" onClick={() => session.current?.input?.arm()}>
              <Gamepad2 />
              {stats.armed ? "Esc で解除" : "操作"}
            </button>
            <button title="入力停止" onClick={() => session.current?.input?.release()}>
              停止
            </button>
            <input
              aria-label="音量"
              type="range"
              value={settings.volume}
              onChange={(e) => {
                session.current?.volume(+e.target.value);
                setSettings({ ...settings, volume: +e.target.value });
              }}
            />
            <button
              title="全画面"
              onClick={() =>
                document.fullscreenElement
                  ? document.exitFullscreen()
                  : document.documentElement.requestFullscreen()
              }
            >
              <Maximize />
            </button>
            <button
              title="統計"
              onClick={() => {
                setStats(latestStats.current);
                setShow(!show);
              }}
            >
              <Activity />
            </button>
            <button onClick={config}>
              <Settings2 />
            </button>
            <button title="切断" onClick={() => stop()}>
              <Power />
            </button>
          </nav>
          {busy && <div className="notice">{status}</div>}
          {settings.touch && (!linuxHost.current || linuxPad.current) && (
            <Pad
              arm={() => session.current?.input?.arm()}
              button={(i, down) => session.current?.input?.button(i, down)}
            />
          )}
          {show && (
            <div className="stats">
              {status}
              <Summary stats={stats} />
              <details>
                <summary>詳細データ</summary>
                <pre>{JSON.stringify(stats, null, 2)}</pre>
              </details>
              {stats.hid === false && (
                <p>
                  {linuxHost.current
                    ? "仮想パッドを使うにはホストで --gamepad を指定してください。"
                    : "パッド未接続。署名済みドライバーと pad-broker の起動を確認してください。"}
                </p>
              )}
              <p>通信量は概算です。Azure 課金量と異なります。</p>
              <a
                href={"data:application/json," + encodeURIComponent(JSON.stringify(stats))}
                download="remote-game.json"
              >
                JSON 保存
              </a>
              {stats.mode === "WSS" && (!linuxHost.current || linuxRtc.current) && (
                <button
                  onClick={() =>
                    settings.mode === "自動"
                      ? connect(settings)
                      : connect({ ...settings, mode: "RTC" }, settings)
                  }
                >
                  WebRTC 再試行
                </button>
              )}
            </div>
          )}
        </>
      ) : (
        <div className="lobby">
          <header>
            <strong>
              <span className="logo">
                <Gamepad2 />
              </span>
              Remote Game
            </strong>
            <button onClick={config}>
              <Settings2 />
              設定
            </button>
          </header>
          <article>
            <div className="art">
              <div className="badge">
                <span />
                REMOTE PLAY
              </div>
              <h1>
                ゲームに
                <br />
                接続する<span>.</span>
              </h1>
              <p>ブラウザからゲームホストを操作</p>
            </div>
            <form
              onSubmit={(e) => {
                e.preventDefault();
                void login();
              }}
            >
              <h2>
                <Monitor />
                接続先
              </h2>
              <label>
                接続先名 <small>任意</small>
              </label>
              <div className="row">
                <input
                  aria-label="接続先名"
                  placeholder="マイ PC"
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                />
                <button type="button" title="保存" disabled={!dest} onClick={() => update()}>
                  <Bookmark />
                  保存
                </button>
              </div>
              <label>ホスト URL</label>
              <div className="box">
                <Globe />
                <input
                  aria-label="ホスト URL"
                  type="url"
                  required
                  value={url}
                  onChange={(e) => {
                    setUrl(e.target.value);
                    if (pass.current) pass.current.value = "";
                  }}
                />
              </div>
              {!dest && <p>HTTPS のホストとポートを入力してください</p>}
              {Object.keys(hosts).length > 0 && (
                <div className="row">
                  <select
                    aria-label="保存済み"
                    value={hosts[dest] ? dest : ""}
                    onChange={(e) => {
                      editing.current = e.target.value;
                      setUrl(e.target.value);
                      setName(hosts[e.target.value]);
                    }}
                  >
                    <option value="" disabled>
                      保存済みから選択
                    </option>
                    {Object.entries(hosts).map(([u, n]) => (
                      <option value={u} key={u}>
                        {n} ・ {u}
                      </option>
                    ))}
                  </select>
                  <button
                    type="button"
                    disabled={!hosts[dest]}
                    title="削除"
                    onClick={() => update(true)}
                  >
                    <Trash2 />
                  </button>
                </div>
              )}
              {local ? (
                <>
                  <label>パスワード</label>
                  <div className="box">
                    <KeyRound />
                    <input
                      aria-label="パスワード"
                      type="password"
                      autoComplete="current-password"
                      required
                      ref={pass}
                      placeholder="ホストのパスワード"
                    />
                  </div>
                </>
              ) : (
                <p>移動先の URL を確認してから認証してください。</p>
              )}
              <button type="button" className="summary" onClick={config}>
                <Settings2 />
                {settings.height}p　{settings.fps} fps ・
                {settings.mode === "自動" ? "通信方式 自動" : settings.mode}
                <ChevronDown />
              </button>
              <button className="primary" disabled={busy || !dest}>
                {busy ? "認証中" : local ? "接続する" : "ホストへ移動"}
                <ArrowRight />
              </button>
              {status && <p role="alert">{status}</p>}
              <p className="hint">
                <ShieldCheck />
                接続先一覧はこのサイト内だけに保存されます
              </p>
            </form>
          </article>
        </div>
      )}
      {panel && (
        <Config
          s={draft}
          set={setDraft}
          close={() => setPanel(false)}
          apply={() => {
            setPanel(false);
            const localOnly = Object.keys(draft).every(
              (key) =>
                ["volume", "fit", "touch", "renderer"].includes(key) ||
                draft[key as keyof Settings] === settings[key as keyof Settings],
            );
            if (online && localOnly) {
              session.current?.volume(draft.volume);
              session.current?.input?.fit(draft.fit);
              session.current?.input?.touch(draft.touch);
              if (settings.renderer !== draft.renderer) session.current?.display(draft.renderer);
              setSettings(draft);
              save("settings", draft);
            } else if (online) void connect(draft, settings);
            else {
              save("settings", draft);
              setSettings(draft);
            }
          }}
        />
      )}
    </main>
  );
}
createRoot(document.getElementById("root")!).render(<App />);
