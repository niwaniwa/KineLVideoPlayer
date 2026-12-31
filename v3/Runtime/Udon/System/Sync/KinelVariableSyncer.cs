using Kinel.VideoPlayer.V3.Scripts.Attribute;
using Kinel.VideoPlayer.V3.Udon.System.Component;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace Kinel.VideoPlayer.V3.Udon.System.Sync
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    [KinelModuleAttribute(KinelModuleCategory.Sync, "Variable Syncer", 30)]
    public class KinelVariableSyncer : KinelVideoListener
    {
        protected new const string DebugPrefix = "[<color=#f0e68c>KineL</color>]";


        [SerializeField] private KinelPlayerController controller;
        [SerializeField] private KinelABLoop abLoop;
        [SerializeField] private float syncInterval = 5.0f;
        [SerializeField] private float driftThreshold = 1.0f;

        // --- Synced variables ---
        [UdonSynced, FieldChangeCallback(nameof(SyncedUrl))]
        private VRCUrl _syncedUrl = VRCUrl.Empty;

        [UdonSynced, FieldChangeCallback(nameof(SyncedVideoStartGlobalTime))]
        private double _syncedVideoStartGlobalTime;

        [UdonSynced, FieldChangeCallback(nameof(SyncedPausedTime))]
        private double _syncedPausedTime;

        [UdonSynced, FieldChangeCallback(nameof(SyncedState))]
        private int _syncedState; // 0=Idle, 1=Playing, 2=Paused, 3=Loading

        [UdonSynced, FieldChangeCallback(nameof(SyncedMediaType))]
        private int _syncedMediaType = 1;

        [UdonSynced, FieldChangeCallback(nameof(SyncedSpeed))]
        private float _syncedSpeed = 1.0f;

        // --- AB Loop synced fields ---
        [UdonSynced, FieldChangeCallback(nameof(SyncedPointA))]
        private float _syncedPointA = -1f;

        [UdonSynced, FieldChangeCallback(nameof(SyncedPointB))]
        private float _syncedPointB = -1f;

        [UdonSynced, FieldChangeCallback(nameof(SyncedABLoopEnabled))]
        private bool _syncedABLoopEnabled;

        [UdonSynced, FieldChangeCallback(nameof(SyncedLoopMode))]
        private int _syncedLoopMode;

        [UdonSynced, FieldChangeCallback(nameof(SyncedLock))]
        private bool _syncedLock;

        // --- Local state ---
        private bool _isRemoteAction;

        // Owner の同期状態とは別に、この端末での先読みの進捗を管理する。
        private const int REMOTE_NONE = 0;
        private const int REMOTE_PENDING = 1;
        private const int REMOTE_LOADING = 2;
        private const int REMOTE_READY = 3;
        private const int REMOTE_STARTING = 4;
        private int _remoteLoadState;
        private bool IsRemoteLoad => _remoteLoadState != REMOTE_NONE;

        private float _lastSyncCheckTime;
        private float _localTimeOffset = 0f;
        private int _loadAttempt;
        private float _loadStartedAt;

        public float LocalTimeOffset => _localTimeOffset;

        private const int STATE_IDLE = 0;
        private const int STATE_PLAYING = 1;
        private const int STATE_PAUSED = 2;
        private const int STATE_LOADING = 3;

        #region FieldChangeCallbacks

        public VRCUrl SyncedUrl
        {
            get => _syncedUrl;
            set
            {
                if (_syncedUrl != null && _syncedUrl.Equals(value)) return;
                _syncedUrl = value;
                if (_syncedUrl == null || _syncedUrl.Equals(VRCUrl.Empty)) return;
                if (Networking.IsOwner(gameObject)) return;

                // 同じ同期データ内のメディア種別が確定してから読み込む。
                _remoteLoadState = REMOTE_PENDING;
            }
        }

        public double SyncedVideoStartGlobalTime
        {
            get => _syncedVideoStartGlobalTime;
            set
            {
                _syncedVideoStartGlobalTime = value;
                Log(
                    $"SyncedVideoStartGlobalTime setter: value={value}, IsOwner={Networking.IsOwner(gameObject)}, state={_syncedState}, IsPlaying={controller.IsPlaying()}, frame={Time.frameCount}");
                // ロード中は再生開始時の OnKinelVideoPlay / Start で位置を合わせる。
                if (Networking.IsOwner(gameObject) || IsRemoteLoad) return;

                if (!controller.IsStream())
                {
                    if (_syncedState == STATE_PLAYING || _syncedState == STATE_PAUSED)
                    {
                        float expected = CalcExpectedPosition();
                        float duration = controller.GetDuration();
                        controller.SetTime(Mathf.Clamp(expected, 0, duration));
                        Log($"Remote video start time received: {value}, expected: {expected}, duration: {duration}");
                    }
                }
            }
        }

        public double SyncedPausedTime
        {
            get => _syncedPausedTime;
            set => _syncedPausedTime = value;
        }

        public int SyncedState
        {
            get => _syncedState;
            set
            {
                int oldState = _syncedState;
                _syncedState = value;
                Log(
                    $"SyncedState setter: {oldState} -> {_syncedState}, IsOwner={Networking.IsOwner(gameObject)}, SyncedVideoStartGlobalTime={_syncedVideoStartGlobalTime}, frame={Time.frameCount}");
                if (Networking.IsOwner(gameObject)) return;

                if (_syncedState == STATE_LOADING && oldState != STATE_LOADING)
                {
                    // 同じ URL を再度指定すると SyncedUrl の変更通知が来ない。
                    _remoteLoadState = REMOTE_PENDING;
                }
                else if (_syncedState == STATE_PAUSED && oldState == STATE_PLAYING)
                {
                    if (IsRemoteLoad && _remoteLoadState != REMOTE_STARTING) return;
                    _remoteLoadState = REMOTE_NONE;
                    _isRemoteAction = true;
                    controller.NowSelectedMediaModule.Pause();
                    _isRemoteAction = false;
                }
                else if (_syncedState == STATE_PLAYING && oldState == STATE_PAUSED && !IsRemoteLoad)
                {
                    _isRemoteAction = true;
                    controller.NowSelectedMediaModule.Play();
                    _isRemoteAction = false;

                    if (!controller.IsStream())
                    {
                        float expected = CalcExpectedPosition();
                        float duration = controller.GetDuration();
                        controller.SetTime(Mathf.Clamp(expected, 0, duration));
                        Log(
                            $"Remote resume: expected={expected:F2}, duration={duration:F2}, syncedStartTime={_syncedVideoStartGlobalTime}");
                    }
                }
                else if (_syncedState == STATE_IDLE && oldState != STATE_IDLE)
                {
                    _remoteLoadState = REMOTE_NONE;
                    _isRemoteAction = true;
                    controller.ResetMedia();
                    _isRemoteAction = false;
                }
            }
        }

        public int SyncedMediaType
        {
            get => _syncedMediaType;
            set
            {
                _syncedMediaType = value;
                if (Networking.IsOwner(gameObject)) return;

                var newType = (KinelMediaType)_syncedMediaType;
                if (controller.NowSelectedType != newType)
                {
                    _isRemoteAction = true;
                    controller.NowSelectedType = newType;
                    _isRemoteAction = false;
                }
            }
        }

        public float SyncedSpeed
        {
            get => _syncedSpeed;
            set
            {
                _syncedSpeed = value;
                if (Networking.IsOwner(gameObject)) return;

                Log($"Remote speed changed: {_syncedSpeed}");
                _isRemoteAction = true;
                controller.SetPlaybackSpeed(_syncedSpeed);
                _isRemoteAction = false;
            }
        }

        public float SyncedPointA
        {
            get => _syncedPointA;
            set
            {
                _syncedPointA = value;
                if (abLoop == null) return;

                if (Networking.IsOwner(gameObject)) return;
                abLoop.ApplyRemotePointA(_syncedPointA);
            }
        }

        public float SyncedPointB
        {
            get => _syncedPointB;
            set
            {
                _syncedPointB = value;
                if (abLoop == null) return;

                if (Networking.IsOwner(gameObject)) return;
                abLoop.ApplyRemotePointB(_syncedPointB);
            }
        }

        public bool SyncedABLoopEnabled
        {
            get => _syncedABLoopEnabled;
            set
            {
                _syncedABLoopEnabled = value;
                if (abLoop == null) return;

                if (Networking.IsOwner(gameObject)) return;
                abLoop.ApplyRemoteABLoopEnabled(_syncedABLoopEnabled);
            }
        }

        public int SyncedLoopMode
        {
            get => _syncedLoopMode;
            set
            {
                _syncedLoopMode = value;
                if (Networking.IsOwner(gameObject)) return;

                _isRemoteAction = true;
                controller.SetLoopMode((LoopMode)_syncedLoopMode);
                _isRemoteAction = false;
            }
        }

        public bool SyncedLock
        {
            get => _syncedLock;
            set
            {
                _syncedLock = value;
                if (Networking.IsOwner(gameObject)) return;

                _isRemoteAction = true;
                controller.SetLock(_syncedLock);
                _isRemoteAction = false;
            }
        }

        #endregion

        #region Lifecycle

        public void Start()
        {
            controller.AddListener(this);
            if (abLoop != null)
                abLoop.AddListener(this);
        }

        public void Update()
        {
            if (SyncedState == STATE_PLAYING && controller.IsPlaying() && !controller.IsStream())
            {
                if (Time.time - _lastSyncCheckTime >= syncInterval)
                {
                    _lastSyncCheckTime = Time.time;
                    DriftCheck();
                }
            }
        }

        #endregion

        #region Listener Events

        public override void OnKinelPostUrlInput(VRCUrl url)
        {
            if (_isRemoteAction) return;
            _remoteLoadState = REMOTE_NONE;
            if (!EnsureOwnership()) return;

            SyncedUrl = url;
            SyncedMediaType = (int)controller.NowSelectedType;
            SyncedState = STATE_LOADING;
            RequestSerialization();
        }

        public override void OnKinelLoadUrl(VRCUrl url)
        {
            // 手動リロードやリトライ時は前回の Ready を引き継がない。
            if (IsRemoteLoad) _remoteLoadState = REMOTE_LOADING;
            _loadAttempt++;
            _loadStartedAt = Time.realtimeSinceStartup;
            Log($"[LOAD #{_loadAttempt}] 読み込み開始 Owner={Networking.IsOwner(gameObject)} 時刻={Networking.GetServerTimeInSeconds():F3} 種別={controller.NowSelectedType} 再読み込み={controller.IsReloading}");
        }

        public override void OnKinelVideoReady()
        {
            Log($"[LOAD #{_loadAttempt}] 準備完了 経過={Time.realtimeSinceStartup - _loadStartedAt:F3}s 状態={_syncedState}");
            if (!IsRemoteLoad)
            {
                // 停止後に届いた古い Ready で再生を再開しない。
                if (_syncedState == STATE_IDLE && !Networking.IsOwner(gameObject) && !controller.IsReloading)
                    controller.DeferPlayOnReady();
                return;
            }

            if (_remoteLoadState == REMOTE_LOADING && _syncedState == STATE_PLAYING)
            {
                _remoteLoadState = REMOTE_STARTING;
                return;
            }

            // 先読みは維持し、Owner の再生開始が届くまで映像・音声を進めない。
            controller.DeferPlayOnReady();
            if (_remoteLoadState == REMOTE_LOADING)
                _remoteLoadState = Networking.IsOwner(gameObject) ? REMOTE_NONE : REMOTE_READY;
        }

        public override void OnKinelVideoStart()
        {
            Log($"[LOAD #{_loadAttempt}] 再生開始 経過={Time.realtimeSinceStartup - _loadStartedAt:F3}s");
            Log(
                $"OnKinelVideoStart: IsOwner={Networking.IsOwner(gameObject)}, IsRemoteAction={_isRemoteAction}, IsRemoteLoad={IsRemoteLoad}, SyncedState={_syncedState}, SyncedVideoStartGlobalTime={_syncedVideoStartGlobalTime}, frame={Time.frameCount}");

            if (_isRemoteAction) return;

            if (IsRemoteLoad)
            {
                SyncRemoteStart();
                return;
            }

            if (controller.IsReloading)
            {
                // reload後は同期位置へ復帰させる。
                // ownerはDriftCheckが走らないため、ここで明示的にseekする必要がある。
                if (!controller.IsStream() && _syncedState == STATE_PLAYING)
                {
                    float expected = CalcExpectedPosition();
                    controller.SetTime(Mathf.Clamp(expected, 0, controller.GetDuration()));
                    Log($"Reload seek: expected={expected:F2}");
                }

                return;
            }

            if (!Networking.IsOwner(gameObject)) return;

            // OnKinelVideoPlay が先に処理済みの場合はスキップ (resume時の二重処理回避用)
            if (SyncedState == STATE_PLAYING)
            {
                Log($"OnKinelVideoStart: already PLAYING, skipping (handled by OnKinelVideoPlay)");
                return;
            }

            SyncedVideoStartGlobalTime = Networking.GetServerTimeInSeconds();
            SyncedState = STATE_PLAYING;
            RequestSerialization();
            Log($"OnKinelVideoStart: fresh start, SyncedVideoStartGlobalTime={_syncedVideoStartGlobalTime}");
        }

        public override void OnKinelVideoPlay()
        {
            Log(
                $"OnKinelVideoPlay: IsOwner={Networking.IsOwner(gameObject)}, IsRemoteAction={_isRemoteAction}, IsRemoteLoad={IsRemoteLoad}, SyncedState={_syncedState}, SyncedVideoStartGlobalTime={_syncedVideoStartGlobalTime}, frame={Time.frameCount}");

            if (_isRemoteAction)
            {
                Log($"Remote video play ignored");
                return;
            }

            if (IsRemoteLoad)
            {
                SyncRemoteStart();
                return;
            }

            if (controller.IsReloading) return;
            // Handler.Play の直接通知より遅れて届く SDK の OnVideoPlay では所有権を取らない。
            if (!Networking.IsOwner(gameObject) && SyncedState == STATE_PLAYING) return;

            EnsureOwnership();

            if (SyncedState == STATE_PAUSED)
            {
                float currentPos = controller.GetTime();
                SyncedVideoStartGlobalTime = Networking.GetServerTimeInSeconds() - currentPos / _syncedSpeed;
                Log($"OnKinelVideoPlay: resume correction, SyncedVideoStartGlobalTime={_syncedVideoStartGlobalTime}");
            }
            else if (SyncedState != STATE_PLAYING)
            {
                // LOADING/IDLE から PLAYING: 新規再生の開始時刻を記録
                SyncedVideoStartGlobalTime = Networking.GetServerTimeInSeconds();
                Log($"OnKinelVideoPlay: fresh play, SyncedVideoStartGlobalTime={_syncedVideoStartGlobalTime}");
            }

            SyncedState = STATE_PLAYING;
            RequestSerialization();

            Log("Synced: VideoPlay (resume)");
        }

        public override void OnKinelVideoPause()
        {
            if (_isRemoteAction)
            {
                Log($"Remote video pause ignored");
                return;
            }

            EnsureOwnership();

            SyncedPausedTime = Networking.GetServerTimeInSeconds();
            SyncedState = STATE_PAUSED;
            RequestSerialization();

            Log("Synced: VideoPause");
        }

        public override void OnKinelVideoEnd()
        {
            if (_isRemoteAction)
            {
                return;
            }

            if (!Networking.IsOwner(gameObject)) return;
            if (controller.IsReloading) return;

            SyncedState = STATE_IDLE;
            RequestSerialization();

            Log("Synced: VideoEnd");
        }

        public override void OnKinelVideoLoop()
        {
            if (_isRemoteAction)
            {
                return;
            }

            if (!Networking.IsOwner(gameObject)) return;

            SyncedVideoStartGlobalTime = Networking.GetServerTimeInSeconds();
            RequestSerialization();

            Log("Synced: VideoLoop");
        }

        public override void OnKinelVideoError(VRC.SDK3.Components.Video.VideoError videoError)
        {
            Log($"[LOAD #{_loadAttempt}] エラー={videoError} 経過={Time.realtimeSinceStartup - _loadStartedAt:F3}s");
            if (IsRemoteLoad)
            {
                _remoteLoadState = controller.IsRetryExhausted() ? REMOTE_NONE : REMOTE_LOADING;
            }

            if (_isRemoteAction) return;
            if (!Networking.IsOwner(gameObject)) return;

            if (controller.IsRetryExhausted())
            {
                SyncedState = STATE_IDLE;
                RequestSerialization();
                Log("Retry exhausted, synced state -> IDLE");
            }
        }

        public override void OnKinelMediaTypeChanged()
        {
            if (_isRemoteAction) return;
            EnsureOwnership();

            SyncedMediaType = (int)controller.NowSelectedType;
            RequestSerialization();
        }

        public override void OnKinelVideoSpeedChanged(float speed)
        {
            if (_isRemoteAction)
            {
                return;
            }

            EnsureOwnership();

            float currentPos = controller.GetTime();
            SyncedVideoStartGlobalTime = Networking.GetServerTimeInSeconds() - currentPos / speed;
            SyncedSpeed = speed;
            RequestSerialization();

            Log($"Synced: SpeedChanged to {speed}");
        }

        public override void OnKinelMediaReset()
        {
            if (_isRemoteAction)
            {
                return;
            }

            EnsureOwnership();

            SyncedState = STATE_IDLE;
            SyncedUrl = VRCUrl.Empty;
            RequestSerialization();
        }

        public override void OnKinelABLoopStateChanged()
        {
            if (abLoop == null) return;
            if (!Networking.IsOwner(gameObject)) return;

            _syncedPointA = abLoop.PointA;
            _syncedPointB = abLoop.PointB;
            _syncedABLoopEnabled = abLoop.IsABLoopEnabled;
            RequestSerialization();
        }

        public override void OnKinelSeek(float time)
        {
            if (_isRemoteAction) return;
            if (!EnsureOwnership()) return;

            SyncedVideoStartGlobalTime = Networking.GetServerTimeInSeconds() - time / _syncedSpeed;

            if (_syncedState == STATE_PAUSED)
            {
                SyncedPausedTime = Networking.GetServerTimeInSeconds();
            }

            RequestSerialization();
            Log($"Synced: Seek, SyncedVideoStartGlobalTime: {SyncedVideoStartGlobalTime}, time: {time}");
        }

        public override void OnKinelLoopModeChanged(LoopMode loopMode)
        {
            if (_isRemoteAction) return;
            // 所有権は奪わない。owner のときだけ同期書き込みする。
            // (late-joiner の _ApplyInitialLoopMode 初期ブロードキャストで所有権を奪取するのを防ぐ。
            //  ユーザーの意図的な loop 変更は KinelUIController.OnLoopToggle が事前に所有権取得済み)
            if (!Networking.IsOwner(gameObject)) return;

            SyncedLoopMode = (int)loopMode;
            RequestSerialization();

            Log($"Synced: LoopModeChanged to {loopMode}");
        }

        public override void OnKinelLocked()
        {
            if (_isRemoteAction) return;
            // 所有権は奪わない。owner のときだけ同期書き込みする。
            // (late-joiner の _ApplyInitialLock 初期ブロードキャストで所有権を奪取するのを防ぐ。
            //  ユーザーの意図的な lock 変更は KinelUIController.OnLockToggle が事前に所有権取得済み)
            if (!Networking.IsOwner(gameObject)) return;

            SyncedLock = true;
            RequestSerialization();

            Log("Synced: Locked");
        }

        public override void OnKinelUnlocked()
        {
            if (_isRemoteAction) return;
            // 所有権は奪わない。owner のときだけ同期書き込みする。
            if (!Networking.IsOwner(gameObject)) return;

            SyncedLock = false;
            RequestSerialization();

            Log("Synced: Unlocked");
        }

        #endregion

        #region VRChat Callbacks

        public override void OnDeserialization()
        {
            if (Networking.IsOwner(gameObject)) return;

            // 各 setter 内では URL・メディア種別・開始時刻・再生状態の受信順が保証されない。
            if (_remoteLoadState == REMOTE_PENDING)
            {
                if (_syncedState == STATE_IDLE || _syncedUrl == null || _syncedUrl.Equals(VRCUrl.Empty))
                {
                    _remoteLoadState = REMOTE_NONE;
                    return;
                }

                Log($"Remote URL received: {_syncedUrl}");
                _remoteLoadState = REMOTE_LOADING;
                _isRemoteAction = true;
                controller.NowSelectedType = (KinelMediaType)_syncedMediaType;
                controller.LoadUrl(_syncedUrl);
                _isRemoteAction = false;
            }
            else if (_remoteLoadState == REMOTE_READY && _syncedState == STATE_PLAYING)
            {
                _remoteLoadState = REMOTE_STARTING;
                controller.NowSelectedMediaModule.Play();
            }
        }

        public override void OnOwnershipTransferred(VRCPlayerApi player)
        {
            if (!player.isLocal) return;

            if (IsRemoteLoad)
            {
                // 読み込み途中のローカル状態で確定済みの開始時刻を上書きしない。
                if (_syncedState == STATE_PLAYING) return;
                if (_syncedState == STATE_PAUSED && _remoteLoadState == REMOTE_LOADING) return;

                // 開始前に旧 Owner が退出した場合は、新 Owner が開始時刻を決める。
                bool ready = _remoteLoadState == REMOTE_READY;
                _remoteLoadState = REMOTE_NONE;
                if (ready && _syncedState == STATE_LOADING)
                    controller.NowSelectedMediaModule.Play();
                return;
            }

            Log("Ownership transferred to local player, snapshotting state");
            SnapshotCurrentState();
            RequestSerialization();
        }

        /// <summary>
        /// ロック中は権限者以外の所有権奪取を拒否する
        /// requester/owner 双方でローカル評価されるため CanOperate は純粋関数
        /// </summary>
        public override bool OnOwnershipRequest(VRCPlayerApi requestingPlayer, VRCPlayerApi newOwner)
        {
            if (!_syncedLock) return true;
            return controller.CanOperate(newOwner);
        }

        #endregion

        /// <summary>
        /// ユーザーの意図的な UI 操作で所有権を取得する。
        /// メディア/初期化コールバックでは所有権を奪わない方針
        /// UI 操作はここで明示取得する。
        /// ロック中の権限判定は OnOwnershipRequest が評価する。
        ///
        /// owner のときだけ同期書き込みする listener(OnKinelLoopModeChanged / OnKinelLocked / OnKinelUnlocked など)を発火させるユーザー起点の入口を新設する場合, 必ず本メソッドを呼ぶ。呼び忘れると非 owner では所有権を取得できず、同期がスキップされる(ローカル反映のみになる)。
        /// </summary>
        public void RequestOwnershipForUserAction()
        {
            EnsureOwnership();
        }

        private void SyncRemoteStart()
        {
            if (_remoteLoadState != REMOTE_STARTING) return;
            if (!controller.IsStream() && _syncedState == STATE_PLAYING)
            {
                float expected = CalcExpectedPosition();
                float duration = controller.GetDuration();
                controller.SetTime(Mathf.Clamp(expected, 0, duration));
                Log($"Remote load seek: expected={expected:F2}, duration={duration:F2}");
            }

            SendCustomEventDelayedFrames(nameof(_ClearRemoteLoad), 1);
        }

        public void _ClearRemoteLoad()
        {
            // 直前の動画の遅延イベントで、新しい動画の待機を解除しない。
            if (_remoteLoadState != REMOTE_STARTING) return;
            _remoteLoadState = REMOTE_NONE;
            Log("Remote load flag cleared");
        }

        #region Local Time Offset

        public void SetLocalTimeOffset(float offset)
        {
            _localTimeOffset = Mathf.Clamp(offset, -5f, 5f);
            Log($"LocalTimeOffset set to {_localTimeOffset:F1}");

            if (SyncedState == STATE_PLAYING && controller.IsPlaying() &&
                !controller.IsStream())
            {
                float expected = CalcExpectedPosition();
                float duration = controller.GetDuration();
                controller.SetTime(Mathf.Clamp(expected, 0, duration));
            }
        }

        #endregion

        #region Private Methods

        private bool EnsureOwnership()
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }

            Log("Ownership ensured");

            return true;
        }

        private void SnapshotCurrentState()
        {
            SyncedMediaType = (int)controller.NowSelectedType;
            SyncedUrl = controller.GetPlayingUrl();
            SyncedSpeed = controller.NowSelectedMediaModule.GetPlaybackSpeed();

            if (controller.IsPlaying())
            {
                SyncedState = STATE_PLAYING;
                SyncedVideoStartGlobalTime = Networking.GetServerTimeInSeconds() - controller.GetTime() / _syncedSpeed;
            }
            else if (controller.IsPaused())
            {
                SyncedState = STATE_PAUSED;
                SyncedPausedTime = Networking.GetServerTimeInSeconds();
                SyncedVideoStartGlobalTime = Networking.GetServerTimeInSeconds() - controller.GetTime() / _syncedSpeed;
            }
            else
            {
                SyncedState = STATE_IDLE;
            }

            if (abLoop != null)
            {
                _syncedPointA = abLoop.PointA;
                _syncedPointB = abLoop.PointB;
                _syncedABLoopEnabled = abLoop.IsABLoopEnabled;
            }

            _syncedLoopMode = (int)controller.LoopMode;
        }

        /// <summary>
        /// 現在のサーバの時刻から期待される動画再生位置を計算する。
        /// SyncedVideoStartGlobalTime は「速度込みの仮想開始時刻」(now - pos/speed) として設定される前提。
        /// </summary>
        private float CalcExpectedPosition()
        {
            return (float)(Networking.GetServerTimeInSeconds() - SyncedVideoStartGlobalTime) * _syncedSpeed +
                   _localTimeOffset;
        }

        private void DriftCheck()
        {
            if (Networking.IsOwner(gameObject)) return; // owner が基準になる為

            float expected = CalcExpectedPosition();
            float actual = controller.GetTime();
            float duration = controller.GetDuration();

            // AB Loop 有効時、expected を A-B 範囲に折り返す
            if (abLoop != null && abLoop.IsABLoopEnabled
                               && abLoop.PointA >= 0f && abLoop.PointB > abLoop.PointA)
            {
                float loopLen = abLoop.PointB - abLoop.PointA;
                if (loopLen > 0f && expected > abLoop.PointB)
                {
                    expected = abLoop.PointA + ((expected - abLoop.PointA) % loopLen);
                }
            }

            if (Mathf.Abs(expected - actual) > driftThreshold)
            {
                Log($"Drift detected: expected={expected:F2}, actual={actual:F2}, correcting");
                controller.SetTime(Mathf.Clamp(expected, 0, duration));
            }
        }

        #endregion
    }
}