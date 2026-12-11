/*!
 * StockLink Scanner Helper
 * ------------------------------------------------------------------
 * Reusable, offline-ready helper for QR / barcode scanning in StockLink.
 *
 * Dependencies (served locally, no CDN required):
 *   ~/lib/html5-qrcode/html5-qrcode.min.js   (camera scanning - required for mountCameraScanner)
 *   ~/lib/qrcode/qrcode.min.js               (QR generation - optional, not used by this file)
 *
 * Exposes: window.StockLinkScanner
 *   - parseCode(rawText)
 *   - playBeep(isSuccess = true)
 *   - lookupInventory(code, facilityId)
 *   - mountCameraScanner(options)
 *
 * Batch QR payload format: SL|<ProductCode>|<BatchNumber>
 */
(function (window, document) {
    'use strict';

    var BATCH_QR_PREFIX = 'SL|';
    var DEFAULT_COOLDOWN_MS = 1300;

    var config = {
        /** Endpoint used by lookupInventory. Override if the app is hosted under a path base. */
        lookupUrl: '/api/inventory/lookup'
    };

    // ------------------------------------------------------------------
    // parseCode
    // ------------------------------------------------------------------

    /**
     * Parses a scanned value.
     * "SL|<ProductCode>|<BatchNumber>" => batch QR; anything else => plain code (barcode, product code, batch no.).
     * The prefix is matched case-insensitively to mirror the server-side lookup logic.
     * @param {string} rawText
     * @returns {{isBatchQr: boolean, raw: string, productCode: (string|null), batchNumber: (string|null)}}
     */
    function parseCode(rawText) {
        var trimmed = (rawText === null || rawText === undefined) ? '' : String(rawText).trim();

        if (trimmed.length >= BATCH_QR_PREFIX.length &&
            trimmed.substring(0, BATCH_QR_PREFIX.length).toUpperCase() === BATCH_QR_PREFIX) {
            var segments = trimmed.split('|');
            var productCode = segments.length > 1 ? segments[1].trim() : '';
            var batchNumber = segments.length > 2 ? segments[2].trim() : '';

            return {
                isBatchQr: true,
                raw: trimmed,
                productCode: productCode || null,
                batchNumber: batchNumber || null
            };
        }

        return {
            isBatchQr: false,
            raw: trimmed,
            productCode: null,
            batchNumber: null
        };
    }

    // ------------------------------------------------------------------
    // playBeep (Web Audio API, no external sound files)
    // ------------------------------------------------------------------

    var audioCtx = null;

    function getAudioContext() {
        if (audioCtx) {
            return audioCtx;
        }
        var Ctor = window.AudioContext || window.webkitAudioContext;
        if (!Ctor) {
            return null;
        }
        try {
            audioCtx = new Ctor();
        } catch (e) {
            audioCtx = null;
        }
        return audioCtx;
    }

    /**
     * Browsers only allow audio after a user gesture. Call this from a click handler
     * (mountCameraScanner does it automatically on the Start button) so later beeps play reliably.
     */
    function unlockAudio() {
        var ctx = getAudioContext();
        if (ctx && ctx.state === 'suspended' && typeof ctx.resume === 'function') {
            ctx.resume().catch(function () { /* ignore */ });
        }
    }

    function scheduleTone(ctx, type, frequency, startAt, duration, peakGain, endFrequency) {
        var osc = ctx.createOscillator();
        var gain = ctx.createGain();

        osc.type = type;
        osc.frequency.setValueAtTime(frequency, startAt);
        if (endFrequency) {
            osc.frequency.exponentialRampToValueAtTime(endFrequency, startAt + duration);
        }

        // Smooth attack/release envelope to avoid clicks.
        gain.gain.setValueAtTime(0.0001, startAt);
        gain.gain.exponentialRampToValueAtTime(peakGain, startAt + 0.012);
        gain.gain.exponentialRampToValueAtTime(0.0001, startAt + duration);

        osc.connect(gain);
        gain.connect(ctx.destination);
        osc.start(startAt);
        osc.stop(startAt + duration + 0.02);
    }

    /**
     * Plays a short confirmation beep (success) or a low warning tone (failure).
     * Fails silently if the Web Audio API is unavailable.
     * @param {boolean} [isSuccess=true]
     */
    function playBeep(isSuccess) {
        if (isSuccess === undefined) {
            isSuccess = true;
        }

        var ctx = getAudioContext();
        if (!ctx) {
            return;
        }

        try {
            if (ctx.state === 'suspended' && typeof ctx.resume === 'function') {
                ctx.resume().catch(function () { /* ignore */ });
            }

            var now = ctx.currentTime + 0.01;
            if (isSuccess !== false) {
                // Bright, short "ding": sine gliding slightly upward.
                scheduleTone(ctx, 'sine', 1046.5, now, 0.13, 0.25, 1318.5);
            } else {
                // Low double "buzz" warning.
                scheduleTone(ctx, 'triangle', 220, now, 0.18, 0.3);
                scheduleTone(ctx, 'triangle', 196, now + 0.22, 0.22, 0.3);
            }
        } catch (e) {
            // Audio is best-effort only.
        }
    }

    // ------------------------------------------------------------------
    // lookupInventory -> GET /api/inventory/lookup
    // ------------------------------------------------------------------

    /**
     * Looks up stock lots by barcode / product code / batch number / SL batch QR payload.
     * @param {string} code
     * @param {(number|string|null)} [facilityId]
     * @returns {Promise<(object|null)>} InventoryLookupResponse JSON, or null when empty / on any error.
     */
    async function lookupInventory(code, facilityId) {
        var normalized = (code === null || code === undefined) ? '' : String(code).trim();
        if (!normalized) {
            return null;
        }

        var url = config.lookupUrl + '?code=' + encodeURIComponent(normalized);
        if (facilityId !== null && facilityId !== undefined && String(facilityId).trim() !== '') {
            url += '&facilityId=' + encodeURIComponent(String(facilityId).trim());
        }

        try {
            var response = await fetch(url, {
                method: 'GET',
                credentials: 'same-origin',
                headers: {
                    'Accept': 'application/json',
                    'X-Requested-With': 'XMLHttpRequest'
                }
            });

            if (!response.ok || response.status === 204) {
                return null;
            }

            var text = await response.text();
            if (!text || !text.trim()) {
                return null;
            }

            var data = JSON.parse(text);
            return (data === null || data === undefined) ? null : data;
        } catch (e) {
            if (window.console && console.warn) {
                console.warn('[StockLinkScanner] Inventory lookup failed:', e);
            }
            return null;
        }
    }

    // ------------------------------------------------------------------
    // mountCameraScanner (Html5Qrcode wrapper)
    // ------------------------------------------------------------------

    function resolveElement(elOrId) {
        if (!elOrId) {
            return null;
        }
        if (typeof elOrId === 'string') {
            return document.getElementById(elOrId);
        }
        return elOrId.nodeType === 1 ? elOrId : null;
    }

    function isLocalhost() {
        var host = window.location.hostname;
        return host === 'localhost' || host === '127.0.0.1' || host === '[::1]' || host === '::1';
    }

    /** Converts camera / library errors into clear English messages. */
    function describeCameraError(err) {
        var name = (err && err.name) ? String(err.name) : '';
        var message = (err && err.message) ? String(err.message) : (typeof err === 'string' ? err : '');
        var text = (name + ' ' + message).toLowerCase();

        if (/notallowed|permission|denied|security/.test(text)) {
            return 'Camera permission was denied. Please allow camera access in your browser settings and try again.';
        }
        if (/notfound|devicesnotfound|no camera|requested device not found|overconstrained/.test(text)) {
            return 'No usable camera was found on this device.';
        }
        if (/notreadable|trackstart|could not start|in use/.test(text)) {
            return 'The camera is already in use by another application or browser tab. Close it and try again.';
        }
        if (/secure|https|insecure/.test(text)) {
            return 'Camera access requires a secure connection (HTTPS) or localhost.';
        }
        if (/abort/.test(text)) {
            return 'Camera start was interrupted. Please try again.';
        }
        return 'Unable to start the camera' + (message ? ': ' + message : '.');
    }

    /**
     * Mounts an Html5Qrcode camera scanner.
     *
     * @param {object} options
     * @param {string}   options.containerId           Id of the element that will host the camera preview (required).
     * @param {function} options.onScan                (parsed, rawText) => void|Promise. Called for each accepted read.
     * @param {number}   [options.cooldownMs=1300]     Minimum time between two accepted reads.
     * @param {(string|Element)} [options.startButton] Start button element or id (alias: startButtonId).
     * @param {(string|Element)} [options.stopButton]  Stop button element or id (alias: stopButtonId).
     * @param {(string|Element)} [options.statusElement] Element or id that receives status / error text (alias: statusElementId).
     * @param {function} [options.onError]             (message, error) => void. Called on camera / permission errors.
     * @param {function} [options.onStateChange]       (isRunning) => void.
     * @param {boolean}  [options.beepOnScan=true]     Play a success beep for every accepted read.
     * @param {boolean}  [options.autoStart=false]     Start the camera immediately.
     * @param {number}   [options.fps=10]
     * @param {(number|object|function)} [options.qrbox=250]
     * @param {number}   [options.aspectRatio]
     * @param {string}   [options.facingMode='environment']  'environment' (back camera) or 'user'.
     * @param {Array}    [options.formatsToSupport]    Html5QrcodeSupportedFormats values (default: all).
     * @returns {{start: function(): Promise<boolean>, stop: function(): Promise<void>, isRunning: function(): boolean,
     *            resetCooldown: function(): void, destroy: function(): Promise<void>}}
     */
    function mountCameraScanner(options) {
        options = options || {};

        var containerId = options.containerId;
        var cooldownMs = (typeof options.cooldownMs === 'number' && options.cooldownMs >= 0)
            ? options.cooldownMs
            : DEFAULT_COOLDOWN_MS;
        var beepOnScan = options.beepOnScan !== false;
        var startBtn = resolveElement(options.startButton || options.startButtonId);
        var stopBtn = resolveElement(options.stopButton || options.stopButtonId);
        var statusEl = resolveElement(options.statusElement || options.statusElementId);

        var scanner = null;
        var running = false;
        var transitioning = false;
        var busy = false;
        var lastAcceptedAt = 0;
        var destroyed = false;

        function setStatus(text, isError) {
            if (!statusEl) {
                return;
            }
            statusEl.textContent = text || '';
            statusEl.classList.toggle('text-danger', !!isError);
            statusEl.classList.toggle('text-muted', !isError);
        }

        function reportError(message, err) {
            setStatus(message, true);
            if (typeof options.onError === 'function') {
                try { options.onError(message, err); } catch (e) { /* ignore */ }
            } else if (window.console && console.warn) {
                console.warn('[StockLinkScanner] ' + message, err || '');
            }
        }

        function updateButtons() {
            if (startBtn) {
                startBtn.disabled = running || transitioning || destroyed;
            }
            if (stopBtn) {
                stopBtn.disabled = !running || transitioning || destroyed;
            }
        }

        function setRunning(value) {
            running = value;
            updateButtons();
            if (typeof options.onStateChange === 'function') {
                try { options.onStateChange(running); } catch (e) { /* ignore */ }
            }
        }

        function checkEnvironment() {
            if (!containerId || !document.getElementById(containerId)) {
                return 'Scanner container "' + (containerId || '') + '" was not found on the page.';
            }
            if (typeof window.Html5Qrcode !== 'function') {
                return 'The scanner library is not loaded. Include ~/lib/html5-qrcode/html5-qrcode.min.js before stocklink-scanner.js.';
            }
            if (window.isSecureContext === false && !isLocalhost()) {
                return 'Camera access requires a secure connection (HTTPS). Please open StockLink over HTTPS.';
            }
            if (!navigator.mediaDevices || typeof navigator.mediaDevices.getUserMedia !== 'function') {
                return 'This browser does not support camera access. Please use a recent version of Chrome, Edge, Firefox, or Safari.';
            }
            return null;
        }

        function handleDecoded(decodedText) {
            if (!running || busy) {
                return;
            }

            var now = Date.now();
            if (now - lastAcceptedAt < cooldownMs) {
                return; // Cooldown: ignore rapid duplicate reads.
            }

            var parsed = parseCode(decodedText);
            if (!parsed.raw) {
                return;
            }

            lastAcceptedAt = now;
            if (beepOnScan) {
                playBeep(true);
            }

            if (typeof options.onScan !== 'function') {
                return;
            }

            try {
                var result = options.onScan(parsed, decodedText);
                if (result && typeof result.then === 'function') {
                    // Block further reads while an async handler (e.g. lookup + increment) is in progress.
                    busy = true;
                    result.then(null, function (e) {
                        if (window.console && console.error) {
                            console.error('[StockLinkScanner] onScan handler failed:', e);
                        }
                    }).then(function () {
                        busy = false;
                        lastAcceptedAt = Date.now();
                    });
                }
            } catch (e) {
                if (window.console && console.error) {
                    console.error('[StockLinkScanner] onScan handler failed:', e);
                }
            }
        }

        function buildScanConfig() {
            var cfg = {
                fps: typeof options.fps === 'number' ? options.fps : 10,
                qrbox: options.qrbox !== undefined ? options.qrbox : 250
            };
            if (typeof options.aspectRatio === 'number') {
                cfg.aspectRatio = options.aspectRatio;
            }
            return cfg;
        }

        function ensureScanner() {
            if (scanner) {
                return scanner;
            }
            var ctorConfig = { verbose: false };
            if (Array.isArray(options.formatsToSupport) && options.formatsToSupport.length) {
                ctorConfig.formatsToSupport = options.formatsToSupport;
            }
            scanner = new window.Html5Qrcode(containerId, ctorConfig);
            return scanner;
        }

        async function start() {
            if (destroyed || running || transitioning) {
                return running;
            }

            var envError = checkEnvironment();
            if (envError) {
                reportError(envError);
                return false;
            }

            transitioning = true;
            updateButtons();
            setStatus('Starting camera…', false);

            try {
                var instance = ensureScanner();
                await instance.start(
                    { facingMode: options.facingMode || 'environment' },
                    buildScanConfig(),
                    handleDecoded,
                    function () { /* per-frame "no code found" callback - intentionally ignored */ }
                );
                transitioning = false;
                lastAcceptedAt = 0;
                setRunning(true);
                setStatus('Camera is active. Point it at a QR code or barcode.', false);
                return true;
            } catch (err) {
                transitioning = false;
                setRunning(false);
                reportError(describeCameraError(err), err);
                return false;
            }
        }

        async function stop() {
            if (!scanner || !running || transitioning) {
                return;
            }

            transitioning = true;
            updateButtons();
            try {
                await scanner.stop();
                try { scanner.clear(); } catch (e) { /* ignore */ }
            } catch (err) {
                if (window.console && console.warn) {
                    console.warn('[StockLinkScanner] Failed to stop camera cleanly:', err);
                }
            } finally {
                transitioning = false;
                busy = false;
                setRunning(false);
                setStatus('Camera stopped.', false);
            }
        }

        function onStartClick(e) {
            if (e) { e.preventDefault(); }
            unlockAudio();
            start();
        }

        function onStopClick(e) {
            if (e) { e.preventDefault(); }
            stop();
        }

        function onPageHide() {
            // Release the camera when navigating away.
            stop();
        }

        if (startBtn) { startBtn.addEventListener('click', onStartClick); }
        if (stopBtn) { stopBtn.addEventListener('click', onStopClick); }
        window.addEventListener('pagehide', onPageHide);
        updateButtons();

        var controller = {
            start: start,
            stop: stop,
            isRunning: function () { return running; },
            resetCooldown: function () { lastAcceptedAt = 0; },
            destroy: async function () {
                await stop();
                destroyed = true;
                if (startBtn) { startBtn.removeEventListener('click', onStartClick); }
                if (stopBtn) { stopBtn.removeEventListener('click', onStopClick); }
                window.removeEventListener('pagehide', onPageHide);
                updateButtons();
                scanner = null;
            }
        };

        if (options.autoStart) {
            start();
        }

        return controller;
    }

    // ------------------------------------------------------------------
    // Public API
    // ------------------------------------------------------------------

    window.StockLinkScanner = {
        config: config,
        DEFAULT_COOLDOWN_MS: DEFAULT_COOLDOWN_MS,
        parseCode: parseCode,
        playBeep: playBeep,
        unlockAudio: unlockAudio,
        lookupInventory: lookupInventory,
        mountCameraScanner: mountCameraScanner
    };
})(window, document);
