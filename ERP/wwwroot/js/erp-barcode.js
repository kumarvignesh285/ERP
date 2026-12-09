/**
 * VMR Qubrix ERP - Unified Barcode & Scanner Client Library
 * Supports USB/Bluetooth HID keyboard scanners (Enter-terminated),
 * ZXing Browser mobile/webcam scanning (1D & QR), manual entry fallback,
 * duplicate scan bounce prevention, and antiforgery-safe REST API calls.
 */
(function (window, document) {
    'use strict';

    const state = {
        activeControls: null,
        activeStream: null,
        activeModalInstance: null,
        lastCameraScanCode: '',
        lastCameraScanAt: 0,
        audioCtx: null
    };

    function getCsrfToken() {
        const el = document.querySelector('input[name="__RequestVerificationToken"]');
        return el ? el.value : '';
    }

    function escapeHtml(str) {
        return String(str ?? '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function playBeep(success = true) {
        try {
            const Ctx = window.AudioContext || window.webkitAudioContext;
            if (!Ctx) return;
            if (!state.audioCtx) state.audioCtx = new Ctx();
            if (state.audioCtx.state === 'suspended') {
                state.audioCtx.resume().catch(() => {});
            }
            const osc = state.audioCtx.createOscillator();
            const gain = state.audioCtx.createGain();
            osc.type = success ? 'sine' : 'sawtooth';
            osc.frequency.value = success ? 1046 : 220;
            gain.gain.value = 0.06;
            osc.connect(gain);
            gain.connect(state.audioCtx.destination);
            osc.start();
            osc.stop(state.audioCtx.currentTime + (success ? 0.09 : 0.22));
        } catch {
            // Audio feedback is optional; ignore browser autoplay blocks.
        }
    }

    function notify(message, type = 'info') {
        if (window.ErpApp && typeof window.ErpApp.notify === 'function') {
            window.ErpApp.notify(message, type);
            return;
        }
        if (window.Swal) {
            window.Swal.fire({
                toast: true,
                position: 'top-end',
                icon: type === 'error' ? 'error' : (type === 'warning' ? 'warning' : 'success'),
                title: message,
                showConfirmButton: false,
                timer: 2600
            });
            return;
        }
        console[type === 'error' ? 'error' : 'log']('[ErpBarcode]', message);
    }

    async function apiFetch(url, options = {}) {
        const method = (options.method || 'GET').toUpperCase();
        const headers = Object.assign({ 'Accept': 'application/json' }, options.headers || {});
        const token = getCsrfToken();
        if (token && method !== 'GET' && method !== 'HEAD') {
            headers['RequestVerificationToken'] = token;
        }
        let body = options.body;
        if (body && typeof body === 'object' && !(body instanceof FormData)) {
            headers['Content-Type'] = 'application/json';
            body = JSON.stringify(body);
        }

        const response = await fetch(url, {
            method,
            headers,
            body,
            credentials: 'same-origin'
        });

        let json = null;
        try {
            json = await response.json();
        } catch {
            json = null;
        }

        const success = response.ok && (!json || json.success !== false);
        const message = (json && json.message) ? json.message : (response.ok ? 'Success' : `Request failed (${response.status})`);
        const data = json && Object.prototype.hasOwnProperty.call(json, 'data') ? json.data : json;

        return { ok: success, httpStatus: response.status, message, data, raw: json };
    }

    async function lookupBarcode(barcode, warehouseId) {
        const clean = String(barcode ?? '').trim();
        if (!clean) {
            return {
                ok: false,
                httpStatus: 400,
                message: 'Please enter or scan a barcode.',
                data: { found: false, status: 'Empty' }
            };
        }
        const qs = new URLSearchParams({ barcode: clean });
        if (warehouseId && Number(warehouseId) > 0) {
            qs.set('warehouseId', String(warehouseId));
        }
        return await apiFetch(`/api/products/barcode?${qs.toString()}`);
    }

    async function renderSvgInto(container, value, type, height = 52) {
        const el = typeof container === 'string' ? document.querySelector(container) : container;
        if (!el) return;
        const clean = String(value ?? '').trim();
        if (!clean) {
            el.innerHTML = '<span class="text-muted small">Enter or generate a barcode to preview</span>';
            return;
        }
        const qs = new URLSearchParams({
            value: clean,
            type: type || 'Code 128',
            height: String(height || 52)
        });
        const res = await apiFetch(`/api/product-barcodes/svg?${qs.toString()}`);
        if (res.ok && res.data && res.data.svg) {
            el.innerHTML = res.data.svg;
        } else {
            el.innerHTML = `<span class="text-danger small">${escapeHtml(res.message || 'Invalid barcode format')}</span>`;
        }
    }

    /**
     * Binds an always-ready USB/Bluetooth/Manual barcode input with:
     * - Enter-key submission
     * - Accidental duplicate bounce guard (default 650ms)
     * - In-flight request locking
     * - Automatic cursor refocus after adding product
     * - F2 keyboard shortcut to focus scanner from anywhere on page
     */
    function attachHardwareScanner(opts) {
        const inputEl = typeof opts.input === 'string' ? document.querySelector(opts.input) : opts.input;
        const btnEl = typeof opts.button === 'string' ? document.querySelector(opts.button) : opts.button;
        if (!inputEl) return null;

        const bounceMs = typeof opts.duplicateCooldownMs === 'number' ? opts.duplicateCooldownMs : 650;
        const refocusDelayMs = typeof opts.refocusDelayMs === 'number' ? opts.refocusDelayMs : 120;
        const autoFocus = opts.autoFocus !== false;
        const clearOnScan = opts.clearOnScan !== false;

        let isProcessing = false;
        let lastCode = '';
        let lastScanAt = 0;

        function focusInput(selectAll = false) {
            if (!document.body.contains(inputEl) || inputEl.disabled) return;
            if (document.querySelector('.modal.show')) return;
            inputEl.focus({ preventScroll: true });
            if (selectAll && inputEl.value) {
                inputEl.select();
            }
        }

        async function triggerScan(source) {
            const rawVal = String(inputEl.value || '').trim();
            if (!rawVal || isProcessing) {
                if (!rawVal) focusInput();
                return;
            }

            const now = Date.now();
            if (source === 'keyboard' && rawVal.toLowerCase() === lastCode.toLowerCase() && (now - lastScanAt) < bounceMs) {
                // Prevent accidental rapid key-repeat / hardware bounce duplicates
                if (clearOnScan) inputEl.value = '';
                return;
            }

            isProcessing = true;
            lastCode = rawVal;
            lastScanAt = now;
            inputEl.classList.add('border-primary');

            try {
                if (typeof opts.onScan === 'function') {
                    await opts.onScan(rawVal, source, inputEl);
                }
            } finally {
                isProcessing = false;
                inputEl.classList.remove('border-primary');
                if (clearOnScan) inputEl.value = '';
                if (autoFocus) {
                    window.setTimeout(() => focusInput(false), refocusDelayMs);
                }
            }
        }

        inputEl.addEventListener('keydown', function (e) {
            if (e.key === 'Enter') {
                e.preventDefault();
                e.stopPropagation();
                triggerScan('keyboard');
            }
        });

        if (btnEl) {
            btnEl.addEventListener('click', function (e) {
                e.preventDefault();
                triggerScan('button');
            });
        }

        if (opts.enableShortcut !== false) {
            document.addEventListener('keydown', function (e) {
                if (e.key === 'F2' || (e.altKey && (e.key === 'b' || e.key === 'B'))) {
                    e.preventDefault();
                    focusInput(true);
                }
            });
        }

        if (autoFocus) {
            window.setTimeout(() => focusInput(false), 180);
        }

        return {
            focus: focusInput,
            trigger: () => triggerScan('manual')
        };
    }

    function ensureCameraModal() {
        let modalEl = document.getElementById('erpBarcodeCameraModal');
        if (modalEl) return modalEl;

        const wrapper = document.createElement('div');
        wrapper.innerHTML = `
<div class="modal fade" id="erpBarcodeCameraModal" tabindex="-1" aria-hidden="true" data-bs-backdrop="static">
  <div class="modal-dialog modal-dialog-centered">
    <div class="modal-content border-0 shadow-lg rounded-4 overflow-hidden">
      <div class="modal-header bg-dark text-white py-2.5 px-3">
        <h6 class="modal-title fw-bold mb-0 d-flex align-items-center gap-2">
          <i class="fa-solid fa-camera text-info"></i>
          <span>Camera Barcode Scanner</span>
        </h6>
        <button type="button" class="btn-close btn-close-white" data-bs-dismiss="modal" aria-label="Close"></button>
      </div>
      <div class="modal-body p-3 bg-light">
        <div class="d-flex gap-2 align-items-center mb-2">
          <select id="erpCameraDeviceSelect" class="form-select form-select-sm flex-grow-1" aria-label="Select Camera">
            <option value="">Detecting cameras...</option>
          </select>
          <button type="button" id="erpCameraRestartBtn" class="btn btn-sm btn-outline-secondary" title="Switch / Restart Camera">
            <i class="fa-solid fa-rotate"></i>
          </button>
        </div>
        <div class="position-relative bg-black rounded-3 overflow-hidden" style="min-height: 260px;">
          <video id="erpCameraVideoPreview" class="w-100 d-block" style="max-height: 320px; object-fit: cover;" muted playsinline autoplay></video>
          <div id="erpCameraReticle" class="position-absolute top-50 start-50 translate-middle border border-2 border-info rounded-3 pointer-events-none"
               style="width: 76%; height: 42%; box-shadow: 0 0 0 9999px rgba(0,0,0,0.38);"></div>
        </div>
        <div id="erpCameraStatusAlert" class="alert alert-info py-2 px-3 small mt-2 mb-0 d-flex align-items-center gap-2">
          <i class="fa-solid fa-spinner fa-spin"></i>
          <span>Initializing camera scanner...</span>
        </div>
      </div>
      <div class="modal-footer py-2 px-3 bg-white justify-content-between">
        <small class="text-muted">Supports Code 128, EAN-13, UPC-A, Code 39 &amp; QR</small>
        <button type="button" class="btn btn-sm btn-secondary" data-bs-dismiss="modal">Stop &amp; Close</button>
      </div>
    </div>
  </div>
</div>`;
        modalEl = wrapper.firstElementChild;
        document.body.appendChild(modalEl);

        modalEl.addEventListener('hidden.bs.modal', function () {
            stopCamera();
        });
        window.addEventListener('beforeunload', stopCamera);
        return modalEl;
    }

    function setCameraStatus(text, variant = 'info') {
        const alertEl = document.getElementById('erpCameraStatusAlert');
        if (!alertEl) return;
        alertEl.className = `alert alert-${variant} py-2 px-3 small mt-2 mb-0 d-flex align-items-center gap-2`;
        const icon = variant === 'danger' ? 'fa-triangle-exclamation'
            : variant === 'success' ? 'fa-circle-check'
            : variant === 'warning' ? 'fa-circle-exclamation'
            : 'fa-camera';
        alertEl.innerHTML = `<i class="fa-solid ${icon}"></i><span>${escapeHtml(text)}</span>`;
    }

    function stopCamera() {
        try {
            if (state.activeControls && typeof state.activeControls.stop === 'function') {
                state.activeControls.stop();
            }
        } catch { /* ignore */ }
        state.activeControls = null;

        try {
            if (state.activeStream) {
                state.activeStream.getTracks().forEach(t => t.stop());
            }
        } catch { /* ignore */ }
        state.activeStream = null;

        try {
            if (window.ZXingBrowser && window.ZXingBrowser.BrowserCodeReader && typeof window.ZXingBrowser.BrowserCodeReader.releaseAllStreams === 'function') {
                window.ZXingBrowser.BrowserCodeReader.releaseAllStreams();
            }
        } catch { /* ignore */ }

        const videoEl = document.getElementById('erpCameraVideoPreview');
        if (videoEl) {
            videoEl.srcObject = null;
        }
    }

    async function startDecodingWithDevice(deviceId, opts) {
        stopCamera();
        const videoEl = document.getElementById('erpCameraVideoPreview');
        if (!videoEl || !window.ZXingBrowser) return;

        setCameraStatus('Requesting camera permission & starting scanner...', 'info');
        try {
            const reader = new window.ZXingBrowser.BrowserMultiFormatReader();
            const decodeCallback = async (result, error, controls) => {
                if (controls && !state.activeControls) {
                    state.activeControls = controls;
                }
                if (result) {
                    const text = String(result.getText ? result.getText() : result.text || '').trim();
                    if (!text) return;

                    const now = Date.now();
                    if (text === state.lastCameraScanCode && (now - state.lastCameraScanAt) < 1200) {
                        return;
                    }
                    state.lastCameraScanCode = text;
                    state.lastCameraScanAt = now;

                    setCameraStatus(`Scanned: ${text}`, 'success');
                    playBeep(true);

                    if (!opts.continuous) {
                        stopCamera();
                        if (state.activeModalInstance) state.activeModalInstance.hide();
                    }
                    if (typeof opts.onScan === 'function') {
                        await opts.onScan(text, 'camera');
                    }
                }
            };

            if (deviceId) {
                state.activeControls = await reader.decodeFromVideoDevice(deviceId, videoEl, decodeCallback);
            } else {
                const constraints = { video: { facingMode: { ideal: 'environment' } }, audio: false };
                state.activeControls = await reader.decodeFromConstraints(constraints, videoEl, decodeCallback);
            }
            setCameraStatus(opts.continuous
                ? 'Scanner active (continuous mode). Point camera at product barcode.'
                : 'Scanner active. Point camera at barcode to capture.', 'info');
        } catch (err) {
            stopCamera();
            let msg = 'Unable to access camera.';
            if (err && err.name === 'NotAllowedError') {
                msg = 'Camera permission denied. Please allow camera access in your browser settings or use manual/USB entry.';
            } else if (err && err.name === 'NotFoundError') {
                msg = 'No camera device was found. Please use a USB scanner or enter the barcode manually.';
            } else if (err && err.name === 'NotReadableError') {
                msg = 'Camera is busy or used by another app. Close other camera apps and try again.';
            } else if (err && err.message) {
                msg = err.message;
            }
            setCameraStatus(msg, 'danger');
        }
    }

    async function openCameraModal(opts = {}) {
        const modalEl = ensureCameraModal();
        const modal = window.bootstrap.Modal.getOrCreateInstance(modalEl);
        state.activeModalInstance = modal;
        modal.show();

        if (!window.isSecureContext && location.hostname !== 'localhost' && location.hostname !== '127.0.0.1') {
            setCameraStatus('Browser camera scanning requires HTTPS or localhost. Use a USB scanner or manual barcode entry on HTTP connections.', 'warning');
            return;
        }
        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
            setCameraStatus('Camera API is not supported in this browser. Use a USB scanner or manual barcode entry.', 'danger');
            return;
        }
        if (!window.ZXingBrowser) {
            setCameraStatus('ZXing barcode scanner library failed to load.', 'danger');
            return;
        }

        const selectEl = document.getElementById('erpCameraDeviceSelect');
        const restartBtn = document.getElementById('erpCameraRestartBtn');

        // Request permission upfront so browser populates camera labels
        try {
            const tempStream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: { ideal: 'environment' } }, audio: false });
            tempStream.getTracks().forEach(t => t.stop());
        } catch (permErr) {
            const denied = permErr && permErr.name === 'NotAllowedError';
            setCameraStatus(
                denied
                    ? 'Camera permission denied. Allow camera access in your browser site settings and retry.'
                    : (permErr?.message || 'Camera unavailable on this device. Use manual or USB input.'),
                'danger'
            );
            return;
        }

        let devices = [];
        try {
            devices = await window.ZXingBrowser.BrowserCodeReader.listVideoInputDevices();
        } catch {
            devices = [];
        }

        if (selectEl) {
            selectEl.innerHTML = '';
            if (devices.length === 0) {
                const opt = document.createElement('option');
                opt.value = '';
                opt.textContent = 'No camera detected';
                selectEl.appendChild(opt);
                setCameraStatus('No cameras found on this device. Please use USB scanner or manual input.', 'danger');
                return;
            }
            let preferredIndex = devices.findIndex(d => /back|rear|environment/i.test(d.label || ''));
            if (preferredIndex < 0) preferredIndex = devices.length > 1 ? 1 : 0;

            devices.forEach((d, idx) => {
                const opt = document.createElement('option');
                opt.value = d.deviceId;
                opt.textContent = d.label || `Camera ${idx + 1}`;
                if (idx === preferredIndex) opt.selected = true;
                selectEl.appendChild(opt);
            });

            selectEl.onchange = () => startDecodingWithDevice(selectEl.value, opts);
        }

        if (restartBtn) {
            restartBtn.onclick = () => startDecodingWithDevice(selectEl ? selectEl.value : '', opts);
        }

        await startDecodingWithDevice(selectEl ? selectEl.value : '', opts);
    }

    /**
     * Shows a modal allowing authorized Purchase staff to register an unknown
     * manufacturer/supplier barcode to an existing active product.
     */
    async function openRegisterUnknownModal(scannedBarcode, onRegistered) {
        let searchRes = await apiFetch('/api/product-barcodes/search?limit=50');
        let prods = (searchRes.ok && Array.isArray(searchRes.data)) ? searchRes.data : [];

        let inferredType = /^\d{13}$/.test(scannedBarcode) ? 'EAN-13'
            : (/^\d{12}$/.test(scannedBarcode) ? 'UPC-A' : 'Code 128');

        const optionsHtml = prods.map(p =>
            `<option value="${p.productId}">${escapeHtml(p.productName)} (${escapeHtml(p.productCode)})</option>`
        ).join('');

        const { value: formVal } = await window.Swal.fire({
            title: 'Unknown Barcode Scanned',
            html: `
                <div class="text-start">
                    <p class="small text-muted mb-2">Barcode <strong class="font-monospace text-dark">${escapeHtml(scannedBarcode)}</strong> is not assigned to any product yet. Link it to an existing product below:</p>
                    <div class="mb-2">
                        <label class="form-label small fw-semibold mb-1">Barcode Type</label>
                        <select id="swalRegBarcodeType" class="form-select form-select-sm">
                            <option value="Code 128" ${inferredType === 'Code 128' ? 'selected' : ''}>Code 128</option>
                            <option value="EAN-13" ${inferredType === 'EAN-13' ? 'selected' : ''}>EAN-13</option>
                            <option value="UPC-A" ${inferredType === 'UPC-A' ? 'selected' : ''}>UPC-A</option>
                            <option value="Code 39">Code 39</option>
                            <option value="QR Code">QR Code</option>
                        </select>
                    </div>
                    <div class="mb-2">
                        <label class="form-label small fw-semibold mb-1">Target Product *</label>
                        <select id="swalRegProductId" class="form-select form-select-sm">${optionsHtml}</select>
                    </div>
                    <div class="form-check form-switch mt-2">
                        <input class="form-check-input" type="checkbox" id="swalRegMakePrimary" />
                        <label class="form-check-label small" for="swalRegMakePrimary">Set as Primary Product Barcode</label>
                    </div>
                </div>`,
            showCancelButton: true,
            confirmButtonText: 'Register & Add Item',
            cancelButtonText: 'Cancel',
            preConfirm: () => {
                const productId = Number(document.getElementById('swalRegProductId')?.value);
                const barcodeType = document.getElementById('swalRegBarcodeType')?.value || 'Code 128';
                const makePrimary = Boolean(document.getElementById('swalRegMakePrimary')?.checked);
                if (!productId) {
                    window.Swal.showValidationMessage('Please select a product.');
                    return false;
                }
                return { productId, barcodeValue: scannedBarcode, barcodeType, makePrimary };
            }
        });

        if (!formVal) return null;

        const regRes = await apiFetch('/api/product-barcodes/register-unknown', {
            method: 'POST',
            body: formVal
        });
        if (!regRes.ok) {
            notify(regRes.message, 'error');
            return null;
        }
        notify('Unknown barcode registered and product added.', 'success');
        if (typeof onRegistered === 'function') {
            await onRegistered(regRes.data);
        }
        return regRes.data;
    }

    /**
     * Reusable barcode integration for Purchase Invoice / Purchase Order / GRN / vouchers.
     */
    function attachVoucherScanner(opts) {
        const inputEl = document.querySelector(opts.input);
        if (!inputEl) return null;

        const feedbackEl = opts.feedback ? document.querySelector(opts.feedback) : null;
        const rateField = opts.mode === 'sales' ? 'salesPrice' : 'purchasePrice';

        async function processCode(code) {
            if (feedbackEl) {
                feedbackEl.innerHTML = `<i class="fa-solid fa-spinner fa-spin text-primary me-1"></i> Looking up ${escapeHtml(code)}...`;
            }

            const res = await lookupBarcode(code);
            let d = res.data || {};

            if ((!res.ok || !d.found) && d.status === 'NotFound' && opts.allowUnknownRegistration && d.allowUnknownBarcodeRegistration) {
                playBeep(false);
                if (feedbackEl) {
                    feedbackEl.innerHTML = `<span class="text-warning"><i class="fa-solid fa-circle-question me-1"></i> Unknown barcode '${escapeHtml(code)}'. Registering...</span>`;
                }
                const reg = await openRegisterUnknownModal(code);
                if (!reg || !reg.found) {
                    if (feedbackEl) feedbackEl.innerHTML = `<span class="text-muted">Unknown barcode skipped.</span>`;
                    return;
                }
                d = reg;
            } else if (!res.ok || !d.found) {
                playBeep(false);
                notify(d.message || res.message, 'error');
                if (feedbackEl) {
                    feedbackEl.innerHTML = `<span class="text-danger"><i class="fa-solid fa-circle-xmark me-1"></i>${escapeHtml(d.message || res.message)}</span>`;
                }
                return;
            }

            const list = typeof opts.getProductsList === 'function' ? opts.getProductsList() : (window.productsList || []);
            if (Array.isArray(list) && !list.some(p => p.id == d.productId)) {
                list.push({
                    id: d.productId,
                    productCode: d.productCode,
                    productName: d.productName,
                    salesPrice: d.salesPrice,
                    purchasePrice: d.purchasePrice,
                    gstPercentage: d.gstPercentage,
                    currentStock: d.currentStock
                });
            }

            const $tbody = window.jQuery(opts.tableSelector || '#itemsTable tbody');
            let $existingRow = null;
            $tbody.find('tr').each(function () {
                if (window.jQuery(this).find('.select2-row').val() == d.productId) {
                    $existingRow = window.jQuery(this);
                    return false;
                }
            });

            window.__erpBarcodeScanningActive = true;
            try {
                let nextQty = 1;
                if ($existingRow) {
                    nextQty = (parseFloat($existingRow.find('.qty-input').val()) || 0) + 1;
                    $existingRow.find('.qty-input').val(nextQty);
                    if (typeof opts.calcRowFn === 'function') opts.calcRowFn($existingRow.find('.qty-input')[0]);
                    $existingRow.addClass('table-success');
                    setTimeout(() => $existingRow.removeClass('table-success'), 650);
                } else {
                    let $targetRow = null;
                    $tbody.find('tr').each(function () {
                        if (!window.jQuery(this).find('.select2-row').val()) {
                            $targetRow = window.jQuery(this);
                            return false;
                        }
                    });
                    if (!$targetRow && typeof opts.addRowFn === 'function') {
                        opts.addRowFn();
                        $targetRow = $tbody.find('tr').last();
                    }
                    if ($targetRow) {
                        const $sel = $targetRow.find('.select2-row');
                        const unitPrice = Number(d[rateField] || 0);
                        if ($sel.find(`option[value="${d.productId}"]`).length === 0) {
                            $sel.append(`<option value="${d.productId}">${escapeHtml(d.productName)} (${escapeHtml(d.productCode)}) | Rate: ₹${unitPrice.toFixed(2)}</option>`);
                        }
                        $sel.val(String(d.productId)).trigger('change');
                        $targetRow.find('.qty-input').val(1);
                        if ($targetRow.find('.rate-input').length) {
                            $targetRow.find('.rate-input').val(unitPrice.toFixed(2));
                        }
                        const withGst = opts.withGstSelector ? window.jQuery(opts.withGstSelector).is(':checked') : false;
                        if ($targetRow.find('.gst-input').length) {
                            $targetRow.find('.gst-input').val(withGst ? Number(d.gstPercentage || 0) : 0);
                        }
                        if (typeof opts.calcRowFn === 'function') opts.calcRowFn($targetRow.find('.qty-input')[0]);
                        $targetRow.addClass('table-success');
                        setTimeout(() => $targetRow.removeClass('table-success'), 650);
                    }
                }
                if (typeof opts.calcTotalsFn === 'function') opts.calcTotalsFn();
                playBeep(true);
                if (feedbackEl) {
                    feedbackEl.innerHTML = `<span class="text-success"><i class="fa-solid fa-circle-check me-1"></i>Added <strong>${escapeHtml(d.productName)}</strong> (Qty: ${nextQty})</span>`;
                }
            } finally {
                setTimeout(() => { window.__erpBarcodeScanningActive = false; }, 140);
            }
        }

        const scanner = attachHardwareScanner({
            input: opts.input,
            button: opts.button,
            autoFocus: false,
            refocusDelayMs: 130,
            onScan: processCode
        });

        const camBtn = opts.cameraButton ? document.querySelector(opts.cameraButton) : null;
        if (camBtn) {
            camBtn.addEventListener('click', function () {
                openCameraModal({ continuous: true, onScan: processCode });
            });
        }

        return scanner;
    }

    window.ErpBarcode = {
        getCsrfToken,
        apiFetch,
        lookupBarcode,
        renderSvgInto,
        attachHardwareScanner,
        attachVoucherScanner,
        openRegisterUnknownModal,
        openCameraModal,
        stopCamera,
        playBeep,
        notify,
        escapeHtml
    };
})(window, document);
