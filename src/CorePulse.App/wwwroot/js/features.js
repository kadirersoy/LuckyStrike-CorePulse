// ==================== COREPULSE v1.5.1 MODULAR FEATURES ====================
(function () {
  'use strict';

  function isEn() {
    return window.currentLang === 'en';
  }

  window.escapeHtml = function (str) {
    if (str === null || str === undefined) return '';
    return String(str)
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  };

  window.corePulseMetaState = window.corePulseMetaState || {
    pollingIntervalMs: 1000,
    isCsvRecording: false,
    csvSampleCount: 0,
    clickThroughCount: 0,
    trayIconMode: 'logo',
    gameHudRules: []
  };

  // ==================== 1. SESSION PEAK / MIN / MAX TRACKER ====================
  const TRACKED_PEAKS = {};
  const PEAK_KEYS = [
    'cpu_temp', 'cpu_usage', 'cpu_max_core_load', 'cpu_power',
    'gpu_temp', 'gpu_usage', 'gpu_power',
    'igpu_temp', 'igpu_usage',
    'ram_temp', 'ram_usage', 'ram_used',
    'nvme1_temp', 'nvme2_temp',
    'eth_down', 'wifi_down'
  ];

  function updateSessionPeaks(getVal, getUnit) {
    for (const k of PEAK_KEYS) {
      const raw = getVal(k);
      if (raw === null || raw === '—' || raw === '--') continue;
      const n = parseMetricNumber(raw);
      if (isNaN(n)) continue;
      const existing = TRACKED_PEAKS[k];
      if (!existing) {
        TRACKED_PEAKS[k] = { min: n, max: n, last: n, unit: getUnit(k) || '' };
      } else {
        if (n < existing.min) existing.min = n;
        if (n > existing.max) existing.max = n;
        existing.last = n;
      }
    }
    renderSparkPeakBadges();
  }

  function formatPeakNum(val, unit) {
    if (val === undefined || val === null || isNaN(val)) return '—';
    const rounded = unit === 'MB/s' || unit === 'W' || unit === 'GB'
      ? (Math.round(val * 10) / 10)
      : Math.round(val);
    return unit ? `${rounded}${unit === '%' || unit === '°C' ? unit : ' ' + unit}` : String(rounded);
  }

  function renderSparkPeakBadges() {
    const cpuTemp = TRACKED_PEAKS.cpu_temp;
    const cpuPow = TRACKED_PEAKS.cpu_power;
    setPeakBadge('spark-cpu_usage', cpuTemp ? `Max ${Math.round(cpuTemp.max)}°C` + (cpuPow ? ` / ${Math.round(cpuPow.max)}W` : '') : '');

    const gpuTemp = TRACKED_PEAKS.gpu_temp;
    const gpuPow = TRACKED_PEAKS.gpu_power;
    setPeakBadge('spark-gpu_usage', gpuTemp ? `Max ${Math.round(gpuTemp.max)}°C` + (gpuPow ? ` / ${Math.round(gpuPow.max)}W` : '') : '');

    const igpuUsage = TRACKED_PEAKS.igpu_usage;
    setPeakBadge('spark-igpu_usage', igpuUsage ? `Max %${Math.round(igpuUsage.max)}` : '');

    const ramTemp = TRACKED_PEAKS.ram_temp;
    const ramUsage = TRACKED_PEAKS.ram_usage;
    setPeakBadge('spark-ram_usage', ramTemp ? `Max ${Math.round(ramTemp.max)}°C` : (ramUsage ? `Max %${Math.round(ramUsage.max)}` : ''));

    const ethDown = TRACKED_PEAKS.eth_down;
    setPeakBadge('spark-eth_down', ethDown ? `Peak ${formatPeakNum(ethDown.max, 'MB/s')}` : '');

    const wifiDown = TRACKED_PEAKS.wifi_down;
    setPeakBadge('spark-wifi_down', wifiDown ? `Peak ${formatPeakNum(wifiDown.max, 'MB/s')}` : '');
  }

  function setPeakBadge(svgId, text) {
    const svg = document.getElementById(svgId);
    if (!svg || !svg.parentElement) return;
    let badge = svg.parentElement.querySelector('.sparkline-peak-badge');
    let resetBtn = svg.parentElement.querySelector('.sparkline-peak-reset');
    if (!text) {
      if (badge) badge.textContent = '';
      if (resetBtn) resetBtn.classList.add('hidden');
      return;
    }
    if (!badge) {
      badge = document.createElement('span');
      badge.className = 'sparkline-peak-badge';
      svg.parentElement.appendChild(badge);
    }
    badge.textContent = text;

    if (!resetBtn) {
      resetBtn = document.createElement('button');
      resetBtn.type = 'button';
      resetBtn.className = 'sparkline-peak-reset ml-1 px-1 rounded text-[10px] text-slate-500 hover:text-cyan-300 hover:bg-slate-800/80 transition-colors cursor-pointer flex-shrink-0 leading-none';
      resetBtn.textContent = '↺';
      resetBtn.addEventListener('click', ev => {
        ev.stopPropagation();
        if (typeof window.resetSessionPeaks === 'function') window.resetSessionPeaks();
      });
      svg.parentElement.appendChild(resetBtn);
    }
    resetBtn.title = isEn() ? 'Reset Session Peaks' : 'Oturum Tepelerini Sıfırla';
    resetBtn.classList.remove('hidden');
  }

  window.resetSessionPeaks = function () {
    for (const k of Object.keys(TRACKED_PEAKS)) {
      delete TRACKED_PEAKS[k];
    }
    renderSparkPeakBadges();
    if (typeof showToast === 'function') {
      showToast(isEn() ? 'Session peak values reset ✓' : 'Oturum tepe değerleri sıfırlandı ✓');
    }
    if (document.getElementById('global-settings-modal') && !document.getElementById('global-settings-modal').classList.contains('hidden') && currentActiveCategory === 'settings') {
      window.renderSettingsBackupTab(document.getElementById('sensor-catalog-container'), document.getElementById('sensor-count-badge'));
    }
  };

  // ==================== 2. CARD CRITICAL THRESHOLD & WEB AUDIO ALERTS ====================
  const ALERT_STORAGE_KEY = 'corepulse_card_alerts_v1';
  const ALERT_COOLDOWN_MS = 15000;
  let cardAlertsMap = {};
  const lastAlertFiredAt = {};
  let sharedAudioCtx = null;

  try {
    const savedAlerts = localStorage.getItem(ALERT_STORAGE_KEY);
    if (savedAlerts) cardAlertsMap = JSON.parse(savedAlerts) || {};
  } catch (e) {
    cardAlertsMap = {};
  }

  const CARD_PRIMARY_ALERT_SENSOR = {
    'card-cpu': { sensorId: 'cpu_temp', unit: '°C', defaultThreshold: 85, labelTr: 'CPU Sıcaklığı', labelEn: 'CPU Temp' },
    'card-gpu': { sensorId: 'gpu_temp', unit: '°C', defaultThreshold: 83, labelTr: 'GPU Sıcaklığı', labelEn: 'GPU Temp' },
    'card-igpu': { sensorId: 'igpu_temp', unit: '°C', defaultThreshold: 85, labelTr: 'iGPU Sıcaklığı', labelEn: 'iGPU Temp' },
    'card-ram': { sensorId: 'ram_temp', unit: '°C', defaultThreshold: 70, labelTr: 'RAM Sıcaklığı', labelEn: 'RAM Temp' },
    'card-cooler': { sensorId: 'cool_pump_rpm', unit: 'RPM', defaultThreshold: 5000, labelTr: 'Pompa Devri', labelEn: 'Pump RPM' },
    'card-mb-temps': { sensorId: 'mb_vrm_temp', unit: '°C', defaultThreshold: 85, labelTr: 'VRM Sıcaklığı', labelEn: 'VRM Temp' },
    'card-storage-1': { sensorId: 'nvme1_temp', unit: '°C', defaultThreshold: 70, labelTr: 'Disk 1 Sıcaklığı', labelEn: 'Drive 1 Temp' },
    'card-storage-2': { sensorId: 'nvme2_temp', unit: '°C', defaultThreshold: 70, labelTr: 'Disk 2 Sıcaklığı', labelEn: 'Drive 2 Temp' },
    'card-storage-3': { sensorId: 'nvme3_temp', unit: '°C', defaultThreshold: 70, labelTr: 'Disk 3 Sıcaklığı', labelEn: 'Drive 3 Temp' },
    'card-storage-4': { sensorId: 'nvme4_temp', unit: '°C', defaultThreshold: 70, labelTr: 'Disk 4 Sıcaklığı', labelEn: 'Drive 4 Temp' },
    'card-storage-5': { sensorId: 'nvme5_temp', unit: '°C', defaultThreshold: 70, labelTr: 'Disk 5 Sıcaklığı', labelEn: 'Drive 5 Temp' },
    'card-storage-6': { sensorId: 'nvme6_temp', unit: '°C', defaultThreshold: 70, labelTr: 'Disk 6 Sıcaklığı', labelEn: 'Drive 6 Temp' }
  };

  function playAlertTone() {
    try {
      const Ctx = window.AudioContext || window.webkitAudioContext;
      if (!Ctx) return;
      if (!sharedAudioCtx) sharedAudioCtx = new Ctx();
      if (sharedAudioCtx.state === 'suspended') sharedAudioCtx.resume();

      const now = sharedAudioCtx.currentTime;
      const freqs = [880, 1174];
      freqs.forEach((f, idx) => {
        const osc = sharedAudioCtx.createOscillator();
        const gain = sharedAudioCtx.createGain();
        osc.type = 'sine';
        osc.frequency.setValueAtTime(f, now + idx * 0.14);
        gain.gain.setValueAtTime(0.06, now + idx * 0.14);
        gain.gain.exponentialRampToValueAtTime(0.001, now + idx * 0.14 + 0.12);
        osc.connect(gain);
        gain.connect(sharedAudioCtx.destination);
        osc.start(now + idx * 0.14);
        osc.stop(now + idx * 0.14 + 0.13);
      });
    } catch (e) { }
  }

  function evaluateCardAlerts(getVal) {
    const now = Date.now();
    for (const [cardId, cfg] of Object.entries(cardAlertsMap)) {
      if (!cfg || !cfg.audioEnabled) continue;
      const meta = CARD_PRIMARY_ALERT_SENSOR[cardId];
      if (!meta) continue;
      const raw = getVal(meta.sensorId);
      const val = parseMetricNumber(raw);
      if (isNaN(val)) continue;
      const threshold = Number(cfg.threshold);
      if (isNaN(threshold) || val < threshold) continue;

      if (lastAlertFiredAt[cardId] && (now - lastAlertFiredAt[cardId]) < ALERT_COOLDOWN_MS) continue;
      lastAlertFiredAt[cardId] = now;

      playAlertTone();
      const cardEl = document.getElementById(cardId);
      if (cardEl) {
        cardEl.classList.remove('card-alert-pulse');
        void cardEl.offsetWidth;
        cardEl.classList.add('card-alert-pulse');
      }
      if (typeof showToast === 'function') {
        const lbl = isEn() ? meta.labelEn : meta.labelTr;
        showToast(isEn()
          ? `⚠️ Alert: ${lbl} reached ${Math.round(val)}${meta.unit} (Limit: ${threshold}${meta.unit})`
          : `⚠️ Uyarı: ${lbl} ${Math.round(val)}${meta.unit} oldu (Eşik: ${threshold}${meta.unit})`);
      }
    }
  }

  window.openCardConfig = function (cardId, title) {
    currentConfigCardId = 'card-' + cardId;
    const modalTitle = document.getElementById('card-modal-title');
    if (modalTitle) {
      modalTitle.innerHTML = `<span>⚙️</span> ${window.escapeHtml(title)}`;
    }
    const meta = CARD_PRIMARY_ALERT_SENSOR[currentConfigCardId];
    const saved = cardAlertsMap[currentConfigCardId] || {};
    const thrInput = document.getElementById('modal-alarm-threshold');
    const toggleInput = document.getElementById('modal-alarm-toggle');
    if (thrInput) {
      thrInput.value = saved.threshold !== undefined ? saved.threshold : (meta ? meta.defaultThreshold : 85);
    }
    if (toggleInput) {
      toggleInput.checked = Boolean(saved.audioEnabled);
    }
    const modal = document.getElementById('card-config-modal');
    if (modal) modal.classList.remove('hidden');
  };

  window.saveCardConfigModal = function () {
    const cid = currentConfigCardId;
    if (cid) {
      const thrInput = document.getElementById('modal-alarm-threshold');
      const toggleInput = document.getElementById('modal-alarm-toggle');
      const meta = CARD_PRIMARY_ALERT_SENSOR[cid];
      const defThr = meta ? meta.defaultThreshold : 85;
      const parsedThr = thrInput ? parseFloat(thrInput.value) : defThr;
      cardAlertsMap[cid] = {
        threshold: isNaN(parsedThr) ? defThr : parsedThr,
        audioEnabled: Boolean(toggleInput && toggleInput.checked)
      };
      try { localStorage.setItem(ALERT_STORAGE_KEY, JSON.stringify(cardAlertsMap)); } catch (e) { }
    }
    if (typeof closeCardConfigModal === 'function') closeCardConfigModal();
    if (typeof showToast === 'function') {
      showToast(isEn() ? 'Card settings saved ✓' : 'Kart ayarları kaydedildi ✓');
    }
  };

  // ==================== 3. EXPANDABLE LIVE CHART MODAL ====================
  const CHART_METRIC_GROUPS = {
    cpu_usage: [
      { key: 'cpu_usage', labelTr: 'CPU Kullanım (%)', labelEn: 'CPU Usage (%)', unit: '%', color: '#34d399', isPct: true },
      { key: 'cpu_max_core_load', labelTr: 'En Yoğun Çekirdek (%)', labelEn: 'Peak Core Load (%)', unit: '%', color: '#f43f5e', isPct: true },
      { key: 'cpu_temp', labelTr: 'CPU Sıcaklık (°C)', labelEn: 'CPU Temp (°C)', unit: '°C', color: '#f59e0b', isPct: false },
      { key: 'cpu_power', labelTr: 'CPU Güç (W)', labelEn: 'CPU Power (W)', unit: 'W', color: '#22d3ee', isPct: false }
    ],
    gpu_usage: [
      { key: 'gpu_usage', labelTr: 'GPU Kullanım (%)', labelEn: 'GPU Usage (%)', unit: '%', color: '#22d3ee', isPct: true },
      { key: 'gpu_temp', labelTr: 'GPU Sıcaklık (°C)', labelEn: 'GPU Temp (°C)', unit: '°C', color: '#f59e0b', isPct: false },
      { key: 'gpu_power', labelTr: 'GPU Güç (W)', labelEn: 'GPU Power (W)', unit: 'W', color: '#a855f7', isPct: false }
    ],
    igpu_usage: [
      { key: 'igpu_usage', labelTr: 'iGPU Kullanım (%)', labelEn: 'iGPU Usage (%)', unit: '%', color: '#34d399', isPct: true }
    ],
    ram_usage: [
      { key: 'ram_usage', labelTr: 'RAM Kullanım (%)', labelEn: 'RAM Usage (%)', unit: '%', color: '#34d399', isPct: true },
      { key: 'ram_used', labelTr: 'Kullanılan Bellek (GB)', labelEn: 'Used Memory (GB)', unit: 'GB', color: '#38bdf8', isPct: false }
    ],
    eth_down: [
      { key: 'eth_down', labelTr: 'LAN İndirme (MB/s)', labelEn: 'LAN Download (MB/s)', unit: 'MB/s', color: '#38bdf8', isPct: false },
      { key: 'eth_up', labelTr: 'LAN Yükleme (MB/s)', labelEn: 'LAN Upload (MB/s)', unit: 'MB/s', color: '#34d399', isPct: false }
    ],
    wifi_down: [
      { key: 'wifi_down', labelTr: 'Wi-Fi İndirme (MB/s)', labelEn: 'Wi-Fi Download (MB/s)', unit: 'MB/s', color: '#38bdf8', isPct: false },
      { key: 'wifi_up', labelTr: 'Wi-Fi Yükleme (MB/s)', labelEn: 'Wi-Fi Upload (MB/s)', unit: 'MB/s', color: '#34d399', isPct: false }
    ]
  };

  let activeChartGroupKey = null;
  let activeChartSeriesKey = null;

  window.openChartDetailModal = function (groupKey) {
    const modal = document.getElementById('chart-detail-modal');
    if (!modal || !CHART_METRIC_GROUPS[groupKey]) return;
    activeChartGroupKey = groupKey;
    activeChartSeriesKey = groupKey;
    modal.classList.remove('hidden');
    renderChartDetailModal();
  };

  window.closeChartDetailModal = function () {
    const modal = document.getElementById('chart-detail-modal');
    if (modal) modal.classList.add('hidden');
    activeChartGroupKey = null;
  };

  window.selectChartSeries = function (seriesKey) {
    activeChartSeriesKey = seriesKey;
    renderChartDetailModal();
  };

  function renderChartDetailModal() {
    if (!activeChartGroupKey) return;
    const modal = document.getElementById('chart-detail-modal');
    if (!modal || modal.classList.contains('hidden')) return;

    const group = CHART_METRIC_GROUPS[activeChartGroupKey] || [];
    const activeMeta = group.find(g => g.key === activeChartSeriesKey) || group[0];
    if (!activeMeta) return;

    const titleEl = document.getElementById('chart-modal-title');
    if (titleEl) {
      titleEl.textContent = isEn() ? activeMeta.labelEn : activeMeta.labelTr;
    }

    const tabsEl = document.getElementById('chart-modal-tabs');
    if (tabsEl) {
      tabsEl.innerHTML = group.map(item => {
        const active = item.key === activeMeta.key;
        const cls = active
          ? 'px-3 py-1 rounded-lg bg-cyan-600 text-white font-bold text-xs cursor-pointer'
          : 'px-3 py-1 rounded-lg bg-slate-800 hover:bg-slate-700 text-slate-300 text-xs cursor-pointer';
        return `<button type="button" onclick="selectChartSeries('${item.key}')" class="${cls}">${window.escapeHtml(isEn() ? item.labelEn : item.labelTr)}</button>`;
      }).join('');
    }

    const arr = (typeof SPARK_HISTORY !== 'undefined' && SPARK_HISTORY[activeMeta.key]) ? SPARK_HISTORY[activeMeta.key] : [];
    const curVal = arr.length > 0 ? arr[arr.length - 1] : NaN;
    const minVal = arr.length > 0 ? Math.min(...arr) : NaN;
    const maxVal = arr.length > 0 ? Math.max(...arr) : NaN;
    const avgVal = arr.length > 0 ? (arr.reduce((a, b) => a + b, 0) / arr.length) : NaN;

    const fmtStat = v => isNaN(v) ? '—' : formatPeakNum(v, activeMeta.unit);
    const setElText = (id, t) => { const el = document.getElementById(id); if (el) el.textContent = t; };
    setElText('chart-stat-current', fmtStat(curVal));
    setElText('chart-stat-min', fmtStat(minVal));
    setElText('chart-stat-avg', fmtStat(avgVal));
    setElText('chart-stat-max', fmtStat(maxVal));
    setElText('chart-sample-count', isEn()
      ? `${arr.length} samples (rolling window up to 300)`
      : `${arr.length} örnek (son 300 ölçüm penceresi)`);

    const svg = document.getElementById('chart-modal-svg');
    if (!svg) return;
    const W = 720, H = 220, PAD_L = 44, PAD_R = 14, PAD_T = 14, PAD_B = 22;
    const plotW = W - PAD_L - PAD_R;
    const plotH = H - PAD_T - PAD_B;

    const minAxis = 0;
    let maxAxis = activeMeta.isPct ? 100 : (arr.length > 0 ? Math.max(1, maxVal * 1.15) : 100);
    if (maxAxis <= minAxis) maxAxis = 10;

    let gridSvg = '';
    for (let i = 0; i <= 4; i++) {
      const y = PAD_T + (plotH * i / 4);
      const tickVal = maxAxis - ((maxAxis - minAxis) * i / 4);
      const tickTxt = activeMeta.unit === 'MB/s' ? tickVal.toFixed(1) : Math.round(tickVal);
      gridSvg += `<line x1="${PAD_L}" y1="${y.toFixed(1)}" x2="${W - PAD_R}" y2="${y.toFixed(1)}" stroke="rgba(51,65,85,0.5)" stroke-dasharray="4,4" />`;
      gridSvg += `<text x="${PAD_L - 6}" y="${(y + 3).toFixed(1)}" text-anchor="end" fill="#64748b" font-size="10" font-family="JetBrains Mono, monospace">${tickTxt}</text>`;
    }

    let seriesSvg = '';
    if (arr.length >= 2) {
      const pts = arr.map((v, idx) => {
        const x = PAD_L + (idx / (arr.length - 1)) * plotW;
        const clamped = Math.max(minAxis, Math.min(maxAxis, v));
        const y = PAD_T + plotH - ((clamped - minAxis) / (maxAxis - minAxis)) * plotH;
        return [x.toFixed(1), y.toFixed(1)];
      });
      const polyPts = pts.map(p => `${p[0]},${p[1]}`).join(' ');
      const areaPts = `${PAD_L},${PAD_T + plotH} ${polyPts} ${(PAD_L + plotW).toFixed(1)},${PAD_T + plotH}`;
      seriesSvg = `
        <polygon points="${areaPts}" fill="${activeMeta.color}" opacity="0.14" />
        <polyline fill="none" stroke="${activeMeta.color}" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round" points="${polyPts}" />
      `;
    } else if (arr.length === 1) {
      const y = PAD_T + plotH - ((Math.max(minAxis, Math.min(maxAxis, arr[0])) - minAxis) / (maxAxis - minAxis)) * plotH;
      seriesSvg = `<line x1="${PAD_L}" y1="${y.toFixed(1)}" x2="${W - PAD_R}" y2="${y.toFixed(1)}" stroke="${activeMeta.color}" stroke-width="2.4" />`;
    }

    svg.innerHTML = gridSvg + seriesSvg;
  }

  // ==================== 4. DYNAMIC FANS (>4) & EXTRA STORAGE DRIVES (3..6) ====================
  const DEFAULT_FAN_SLOT_NAMES = [
    'PUMP Fan 1 (Pompa)',
    'CPU Fan 1 (Radyatör)',
    'SYS Fan 1 (Ön/Yan)',
    'SYS Fan 5 (Egzoz)'
  ];

  function syncDynamicFans(getVal) {
    const namesRaw = getVal('cool_fan_names_json');
    if (namesRaw) {
      try {
        const names = JSON.parse(namesRaw);
        if (Array.isArray(names)) {
          for (let i = 0; i < 4; i++) {
            const slot = document.getElementById(`slot-cooler-${i + 1}`);
            if (!slot || slot.hasAttribute('data-custom-sensor-id')) continue;
            const labelSpan = slot.querySelector('.text-slate-300');
            if (labelSpan && names[i] && labelSpan.dataset.userEdited !== '1') {
              labelSpan.textContent = names[i];
            } else if (labelSpan && !names[i] && labelSpan.dataset.userEdited !== '1') {
              labelSpan.textContent = DEFAULT_FAN_SLOT_NAMES[i];
            }
          }
        }
      } catch (e) { }
    }

    const extraContainer = document.getElementById('extra-fans-cooler');
    if (!extraContainer) return;

    const extraRaw = getVal('cool_extra_fans_json');
    if (!extraRaw) {
      extraContainer.innerHTML = '';
      return;
    }

    let extraFans = [];
    try {
      extraFans = JSON.parse(extraRaw) || [];
    } catch (e) {
      extraFans = [];
    }

    if (!Array.isArray(extraFans) || extraFans.length === 0) {
      extraContainer.innerHTML = '';
      return;
    }

    let html = '';
    extraFans.forEach((fan, idx) => {
      const pct = Math.max(0, Math.min(100, Number(fan.percent) || 0));
      const rpmVal = fan.value !== undefined ? fan.value : '—';
      const grade = typeof getMetricColorGrade === 'function'
        ? getMetricColorGrade('cool_exhaust_rpm', rpmVal, 'RPM', pct, null)
        : { hex: '#22d3ee', barGradient: 'linear-gradient(90deg, #06b6d4, #22d3ee)', glow: 'rgba(34,211,238,0.6)' };

      html += `
        <div id="slot-cooler-extra-${idx + 5}" class="metric-slot relative bg-slate-900/60 p-2 rounded-xl border border-slate-800/80 space-y-1">
          <div class="flex items-center justify-between">
            <div class="flex items-center gap-2 min-w-0">
              <span class="slot-status-dot w-2 h-2 rounded-full flex-shrink-0" style="background-color:${grade.hex};box-shadow:0 0 8px ${grade.glow};"></span>
              <span class="text-xs text-slate-300 font-medium font-sans truncate">${window.escapeHtml(fan.name || `Fan ${idx + 5}`)}</span>
            </div>
            <span class="text-sm font-bold font-mono flex-shrink-0" style="color:${grade.hex};">${window.escapeHtml(rpmVal)} RPM (%${Math.round(pct)})</span>
          </div>
          <div class="w-full h-1.5 bg-slate-800 rounded-full overflow-hidden">
            <div class="h-full rounded-full" style="width:${pct}%;background:${grade.barGradient};"></div>
          </div>
        </div>
      `;
    });
    extraContainer.innerHTML = html;
  }

  function ensureStorageCatalogEntries(slotNum) {
    if (typeof SENSOR_CATALOG === 'undefined' || !SENSOR_CATALOG.storage) return;
    const sensors = SENSOR_CATALOG.storage.sensors;
    const prefix = `nvme${slotNum}`;
    if (sensors.some(s => s.id === `${prefix}_temp`)) return;

    const label = isEn() ? `Drive ${slotNum}` : `Disk ${slotNum}`;
    sensors.push(
      { id: `${prefix}_temp`, name: `${label} ${isEn() ? 'Temp' : 'Sıcaklık'}`, value: '—', unit: '°C', percent: 0, defaultMax: 85, desc: `Drive ${slotNum} Temperature` },
      { id: `${prefix}_usage`, name: `${label} ${isEn() ? 'Usage' : 'Kullanım'}`, value: '—', unit: '%', percent: 0, defaultMax: 100, desc: `Drive ${slotNum} Used %` },
      { id: `${prefix}_read`, name: `${label} ${isEn() ? 'Read' : 'Okuma'}`, value: '0', unit: 'MB/s', percent: 0, defaultMax: 7000, desc: `Drive ${slotNum} Read MB/s` },
      { id: `${prefix}_write`, name: `${label} ${isEn() ? 'Write' : 'Yazma'}`, value: '0', unit: 'MB/s', percent: 0, defaultMax: 6000, desc: `Drive ${slotNum} Write MB/s` },
      { id: `${prefix}_health`, name: `${label} ${isEn() ? 'Health' : 'Sağlığı'}`, value: '—', unit: '%', percent: 0, defaultMax: 100, desc: `Drive ${slotNum} Health` },
      { id: `${prefix}_free`, name: `${label} ${isEn() ? 'Free Space' : 'Kalan Alan'}`, value: '—', unit: 'GB', percent: 0, defaultMax: 1000, desc: `Drive ${slotNum} Free Space` }
    );
  }

  function buildDynamicStorageCardHtml(n) {
    const title = isEn() ? `Storage ${n}` : `Depolama ${n}`;
    const tempLbl = isEn() ? `Drive ${n} Temp` : `Disk ${n} Sıcaklık`;
    const usageLbl = isEn() ? `Drive ${n} Usage` : `Disk ${n} Kullanım`;
    const readLbl = isEn() ? 'Read' : 'Okuma';
    const writeLbl = isEn() ? 'Write' : 'Yazma';
    const healthLbl = isEn() ? 'Drive Health' : 'Sürücü Sağlığı';
    const freeLbl = isEn() ? 'Free Space' : 'Kalan Alan';
    const addLbl = isEn() ? 'Add Metric' : 'Metrik Ekle';
    const widthLbl = isEn() ? 'Width:' : 'Genişlik:';
    const defLbl = isEn() ? 'Default' : 'Varsayılan';

    return `
      <div class="flex-1 flex flex-col justify-between">
        <div class="pb-2 border-b border-slate-800/80 mb-1.5">
          <div class="flex items-center justify-between">
            <span class="text-xs font-bold uppercase tracking-wider text-cyan-400 font-mono">${title}</span>
            <div class="card-header-actions flex items-center gap-1.5">
              <button onclick="toggleCardLock('card-storage-${n}', this)" class="btn-card-lock text-slate-400 hover:text-cyan-400 text-xs p-1 rounded hover:bg-slate-800 transition-colors cursor-pointer" title="Lock / Resize">🔒</button>
              <button onclick="openCardConfig('storage-${n}', '${title}')" class="text-slate-500 hover:text-cyan-400 text-xs p-1 rounded hover:bg-slate-800 transition-colors cursor-pointer" title="Settings">⚙️</button>
            </div>
          </div>
          <div class="flex items-center justify-between gap-2 mt-0.5">
            <h2 id="card-header-storage-${n}" onclick="editItemPrompt('${title}', this.innerText, this)" class="text-sm font-bold text-white truncate transition-colors min-w-0">Depolama Birimi ${n}</h2>
            <span id="card-drive-badge-${n}" class="px-1.5 py-0.5 rounded-md bg-slate-800/90 border border-slate-700 text-cyan-300 font-mono text-[11px] font-bold flex-shrink-0"></span>
          </div>
        </div>

        <div id="slots-container-storage-${n}" class="flex-1 flex flex-col justify-between space-y-2">
          <div class="grid grid-cols-2 gap-2">
            <div id="slot-storage-${n}-1" onclick="openSlotFormatConfig('storage-${n}', 1)" class="metric-slot group relative bg-slate-900/60 p-1.5 rounded-xl border border-slate-800/80 flex flex-col items-center justify-center text-center">
              <button onclick="event.stopPropagation(); removeSlot(this)" class="slot-remove-btn hidden absolute -top-1.5 -right-1.5 w-5 h-5 rounded-full bg-rose-600 hover:bg-rose-500 text-white text-[10px] font-bold items-center justify-center shadow cursor-pointer z-10">✕</button>
              <div class="relative w-20 h-20 flex items-center justify-center my-0.5">
                <svg class="w-full h-full transform -rotate-90" viewBox="0 0 36 36">
                  <path class="text-slate-800" stroke-width="3.2" stroke="currentColor" fill="none" d="M18 2.0845 a 15.9155 15.9155 0 0 1 0 31.831 a 15.9155 15.9155 0 0 1 0 -31.831" />
                  <path class="text-emerald-400" stroke-dasharray="0, 100" stroke-width="3.2" stroke-linecap="round" stroke="currentColor" fill="none" d="M18 2.0845 a 15.9155 15.9155 0 0 1 0 31.831 a 15.9155 15.9155 0 0 1 0 -31.831" />
                </svg>
                <div class="absolute flex flex-col items-center"><span class="text-sm font-bold text-slate-400 font-mono leading-none">—</span></div>
              </div>
              <span class="slot-label text-xs text-slate-300 font-semibold truncate w-full mt-0.5">${tempLbl}</span>
            </div>
            <div id="slot-storage-${n}-2" data-gauge-display="both" onclick="openSlotFormatConfig('storage-${n}', 2)" class="metric-slot group relative bg-slate-900/60 p-1.5 rounded-xl border border-slate-800/80 flex flex-col items-center justify-center text-center">
              <button onclick="event.stopPropagation(); removeSlot(this)" class="slot-remove-btn hidden absolute -top-1.5 -right-1.5 w-5 h-5 rounded-full bg-rose-600 hover:bg-rose-500 text-white text-[10px] font-bold items-center justify-center shadow cursor-pointer z-10">✕</button>
              <div class="relative w-20 h-20 flex items-center justify-center my-0.5">
                <svg class="w-full h-full transform -rotate-90" viewBox="0 0 36 36">
                  <path class="text-slate-800" stroke-width="3.2" stroke="currentColor" fill="none" d="M18 2.0845 a 15.9155 15.9155 0 0 1 0 31.831 a 15.9155 15.9155 0 0 1 0 -31.831" />
                  <path class="text-cyan-400" stroke-dasharray="0, 100" stroke-width="3.2" stroke-linecap="round" stroke="currentColor" fill="none" d="M18 2.0845 a 15.9155 15.9155 0 0 1 0 31.831 a 15.9155 15.9155 0 0 1 0 -31.831" />
                </svg>
                <div class="absolute flex flex-col items-center"><span class="text-sm font-bold text-cyan-400 font-mono leading-none">—</span></div>
              </div>
              <span class="slot-label text-xs text-slate-300 font-semibold truncate w-full mt-0.5">${usageLbl}</span>
            </div>
          </div>
          <div class="space-y-1.5">
            <div id="slot-storage-${n}-3" onclick="openSlotFormatConfig('storage-${n}', 3)" class="metric-slot group relative bg-slate-900/60 p-2 rounded-xl border border-slate-800/80 space-y-1">
              <button onclick="event.stopPropagation(); removeSlot(this)" class="slot-remove-btn hidden absolute -top-1.5 -right-1.5 w-5 h-5 rounded-full bg-rose-600 hover:bg-rose-500 text-white text-[10px] font-bold items-center justify-center shadow cursor-pointer z-10">✕</button>
              <div class="flex items-center justify-between"><span class="text-xs text-slate-300 font-medium">${readLbl}</span><span class="text-sm font-bold text-cyan-300 font-mono">0 MB/s</span></div>
              <div class="w-full h-1.5 bg-slate-800 rounded-full overflow-hidden"><div class="h-full bg-gradient-to-r from-blue-500 to-cyan-400 rounded-full" style="width:0%;"></div></div>
            </div>
            <div id="slot-storage-${n}-4" onclick="openSlotFormatConfig('storage-${n}', 4)" class="metric-slot group relative bg-slate-900/60 p-2 rounded-xl border border-slate-800/80 space-y-1">
              <button onclick="event.stopPropagation(); removeSlot(this)" class="slot-remove-btn hidden absolute -top-1.5 -right-1.5 w-5 h-5 rounded-full bg-rose-600 hover:bg-rose-500 text-white text-[10px] font-bold items-center justify-center shadow cursor-pointer z-10">✕</button>
              <div class="flex items-center justify-between"><span class="text-xs text-slate-300 font-medium">${writeLbl}</span><span class="text-sm font-bold text-cyan-300 font-mono">0 MB/s</span></div>
              <div class="w-full h-1.5 bg-slate-800 rounded-full overflow-hidden"><div class="h-full bg-gradient-to-r from-blue-500 to-indigo-500 rounded-full" style="width:0%;"></div></div>
            </div>
          </div>
          <div class="grid grid-cols-2 gap-2 text-xs font-mono">
            <div id="slot-storage-${n}-5" onclick="openSlotFormatConfig('storage-${n}', 5)" class="metric-slot group relative bg-slate-950/50 p-2 rounded-xl border border-slate-800/60">
              <button onclick="event.stopPropagation(); removeSlot(this)" class="slot-remove-btn hidden absolute -top-1.5 -right-1.5 w-5 h-5 rounded-full bg-rose-600 hover:bg-rose-500 text-white text-[10px] font-bold items-center justify-center shadow cursor-pointer z-10">✕</button>
              <span class="text-slate-400 block text-[10px] font-sans">${healthLbl}</span>
              <span class="font-bold text-emerald-400 text-sm font-mono mt-0.5 block">—</span>
            </div>
            <div id="slot-storage-${n}-6" onclick="openSlotFormatConfig('storage-${n}', 6)" class="metric-slot group relative bg-slate-950/50 p-2 rounded-xl border border-slate-800/60">
              <button onclick="event.stopPropagation(); removeSlot(this)" class="slot-remove-btn hidden absolute -top-1.5 -right-1.5 w-5 h-5 rounded-full bg-rose-600 hover:bg-rose-500 text-white text-[10px] font-bold items-center justify-center shadow cursor-pointer z-10">✕</button>
              <span class="text-slate-400 block text-[10px] font-sans">${freeLbl}</span>
              <span class="font-bold text-cyan-400 text-sm font-mono mt-0.5 block">—</span>
            </div>
          </div>
        </div>
        <div class="card-add-metric-bar hidden mt-1.5 pt-1.5 border-t border-slate-800/80 flex items-center justify-center">
          <button onclick="addNewMetricSlot('storage-${n}')" class="w-full py-1 px-3 rounded-lg bg-slate-900/80 hover:bg-cyan-950/60 border border-dashed border-slate-700 hover:border-cyan-500 text-cyan-400 hover:text-cyan-300 text-xs font-semibold flex items-center justify-center gap-1.5 transition-all cursor-pointer">
            <span>➕</span><span>${addLbl}</span>
          </button>
        </div>
      </div>
      <div class="card-resize-bar hidden mt-1.5 pt-1.5 border-t border-cyan-800/50 flex items-center justify-between text-[11px] text-cyan-300 font-mono">
        <span>${widthLbl}</span>
        <div class="flex items-center gap-1">
          <button onclick="setCardFlex('card-storage-${n}', 'default', this)" class="px-2 py-0.5 rounded bg-cyan-700 text-white font-bold">${defLbl}</button>
          <button onclick="setCardFlex('card-storage-${n}', '2x', this)" class="px-2 py-0.5 rounded bg-slate-800 hover:bg-cyan-700 text-white">2x</button>
          <button onclick="setCardFlex('card-storage-${n}', '3x', this)" class="px-2 py-0.5 rounded bg-slate-800 hover:bg-cyan-700 text-white">3x</button>
        </div>
      </div>
    `;
  }

  function syncDynamicStorageCards(getVal, getUnit, getPct) {
    const extraCount = Math.max(0, Math.min(4, parseInt(getVal('disk_extra_count') || '0', 10) || 0));
    const container = document.getElementById('standard-view');
    if (!container) return;
    let changed = false;

    for (let n = 3; n <= 6; n++) {
      const cardId = `card-storage-${n}`;
      let cardEl = document.getElementById(cardId);
      if (n <= 2 + extraCount) {
        ensureStorageCatalogEntries(n);
        if (typeof DEFAULT_SLOT_SENSOR_MAP !== 'undefined') {
          DEFAULT_SLOT_SENSOR_MAP[`storage-${n}-1`] = `nvme${n}_temp`;
          DEFAULT_SLOT_SENSOR_MAP[`storage-${n}-2`] = `nvme${n}_usage`;
          DEFAULT_SLOT_SENSOR_MAP[`storage-${n}-3`] = `nvme${n}_read`;
          DEFAULT_SLOT_SENSOR_MAP[`storage-${n}-4`] = `nvme${n}_write`;
          DEFAULT_SLOT_SENSOR_MAP[`storage-${n}-5`] = `nvme${n}_health`;
          DEFAULT_SLOT_SENSOR_MAP[`storage-${n}-6`] = `nvme${n}_free`;
        }
        if (!cardEl) {
          cardEl = document.createElement('section');
          cardEl.id = cardId;
          cardEl.setAttribute('draggable', 'false');
          cardEl.dataset.cardSpan = 'auto';
          cardEl.className = 'card-item bg-[#111622] border border-slate-800 rounded-2xl p-3.5 shadow-xl flex flex-col justify-between';
          cardEl.innerHTML = buildDynamicStorageCardHtml(n);
          const prevCard = document.getElementById(`card-storage-${n - 1}`) || document.getElementById('card-storage-2');
          if (prevCard && prevCard.nextSibling) {
            container.insertBefore(cardEl, prevCard.nextSibling);
          } else {
            container.appendChild(cardEl);
          }
          changed = true;
        }

        const name = getVal(`hw_disk${n}_name`);
        const drv = getVal(`hw_disk${n}_drive`);
        const headerEl = document.getElementById(`card-header-storage-${n}`);
        if (headerEl && name && headerEl.dataset.userEdited !== '1') {
          headerEl.textContent = name;
          headerEl.title = name;
        }
        const badgeEl = document.getElementById(`card-drive-badge-${n}`);
        if (badgeEl) {
          badgeEl.textContent = drv || '';
          badgeEl.classList.toggle('hidden', !drv);
        }

        const prefix = `nvme${n}`;
        const metrics = [
          [1, `${prefix}_temp`, '°C'],
          [2, `${prefix}_usage`, '%'],
          [3, `${prefix}_read`, 'MB/s'],
          [4, `${prefix}_write`, 'MB/s'],
          [5, `${prefix}_health`, '%'],
          [6, `${prefix}_free`, 'GB']
        ];
        metrics.forEach(([idx, sKey, defUnit]) => {
          const v = getVal(sKey);
          if (v !== null && typeof updateSlot === 'function') {
            updateSlot(`slot-storage-${n}-${idx}`, v, getUnit(sKey) || defUnit, getPct(sKey), false, sKey);
          }
        });
      } else if (cardEl) {
        cardEl.remove();
        changed = true;
      }
    }

    if (changed) {
      if (typeof setupDragAndDrop === 'function') setupDragAndDrop();
      if (typeof setupSlotDragAndDrop === 'function') setupSlotDragAndDrop();
      if (typeof rebalanceDashboardGrid === 'function') rebalanceDashboardGrid();
    }
  }

  function syncGpuFanPill(getVal, getPct) {
    const pill = document.getElementById('gpu-fan-pill');
    if (!pill) return;
    const raw = getVal('gpu_fan_rpm');
    if (raw === null || raw === undefined || raw === '—' || raw === '--') {
      pill.classList.add('hidden');
      return;
    }
    const rpm = Math.round(parseMetricNumber(raw));
    if (isNaN(rpm)) {
      pill.classList.add('hidden');
      return;
    }
    const pctRaw = getPct('gpu_fan_rpm');
    const pct = (pctRaw !== undefined && pctRaw !== null && !isNaN(pctRaw)) ? Math.round(Number(pctRaw)) : null;
    pill.textContent = pct !== null ? `🌀 ${rpm} RPM (%${pct})` : `🌀 ${rpm} RPM`;
    pill.title = isEn() ? 'GPU Fan Speed' : 'GPU Fan Devri';
    pill.classList.remove('hidden');
  }

  // ==================== 5. SETTINGS, POLLING, CSV & PROFILE BACKUP TAB ====================
  window.renderSettingsBackupTab = function (container, badge) {
    if (!container) return;
    if (badge) {
      badge.textContent = isEn() ? 'App Settings, Telemetry Logging & Backup' : 'Uygulama Ayarları, CSV Kayıt & Profil Yedekleme';
    }

    const meta = window.corePulseMetaState || {};
    const curPoll = Number(meta.pollingIntervalMs) || 1000;
    const curTrayMode = meta.trayIconMode || 'logo';
    const gameRules = Array.isArray(meta.gameHudRules) ? meta.gameHudRules : [];
    const isRec = Boolean(meta.isCsvRecording);
    const sampleCount = Number(meta.csvSampleCount) || 0;
    const ctCount = Number(meta.clickThroughCount) || 0;

    const pollBtns = [
      [500, '500 ms'],
      [1000, isEn() ? '1 sec' : '1 sn'],
      [2000, isEn() ? '2 sec' : '2 sn'],
      [5000, isEn() ? '5 sec' : '5 sn']
    ].map(([ms, lbl]) => {
      const active = curPoll === ms;
      const cls = active
        ? 'px-3 py-1.5 rounded-lg bg-cyan-600 text-white font-bold text-xs cursor-pointer'
        : 'px-3 py-1.5 rounded-lg bg-slate-800 hover:bg-slate-700 text-slate-300 text-xs cursor-pointer';
      return `<button type="button" onclick="setCorePulsePollingInterval(${ms})" class="${cls}">${lbl}</button>`;
    }).join('');

    const trayBtns = [
      ['logo', isEn() ? 'Logo' : 'Logo'],
      ['cpu_temp', 'CPU °C'],
      ['gpu_temp', 'GPU °C']
    ].map(([mKey, lbl]) => {
      const active = curTrayMode === mKey;
      const cls = active
        ? 'px-3 py-1.5 rounded-lg bg-cyan-600 text-white font-bold text-xs cursor-pointer'
        : 'px-3 py-1.5 rounded-lg bg-slate-800 hover:bg-slate-700 text-slate-300 text-xs cursor-pointer';
      return `<button type="button" onclick="setCorePulseTrayIconMode('${mKey}')" class="${cls}">${lbl}</button>`;
    }).join('');

    const dashOptions = (typeof customDashboards !== 'undefined' && Array.isArray(customDashboards) ? customDashboards : [])
      .map(d => `<option value="${window.escapeHtml(d.id)}">${window.escapeHtml((d.icon || '🎯') + ' ' + (d.name || d.id))}</option>`)
      .join('');

    const rulesHtml = gameRules.length === 0
      ? `<div class="text-[11px] text-slate-500 italic py-1">${isEn() ? 'No auto-HUD rules configured yet.' : 'Henüz otomatik HUD kuralı eklenmedi.'}</div>`
      : gameRules.map((r, idx) => {
          const proc = r.ProcessName || r.processName || '';
          const dId = r.DashboardId || r.dashboardId || '';
          const boost = r.BoostPollingMs || r.boostPollingMs || 500;
          const dashObj = typeof customDashboards !== 'undefined' ? customDashboards.find(d => d.id === dId) : null;
          const dashName = dashObj ? `${dashObj.icon || '🎯'} ${dashObj.name}` : dId;
          return `
            <div class="flex items-center justify-between gap-2 px-2.5 py-1.5 rounded-lg bg-slate-950/70 border border-slate-800/80">
              <div class="flex items-center gap-2 min-w-0">
                <span class="font-mono text-cyan-300 font-bold truncate">${window.escapeHtml(proc)}</span>
                <span class="text-slate-500">→</span>
                <span class="text-slate-200 truncate">${window.escapeHtml(dashName)}</span>
                <span class="px-1.5 py-0.5 rounded bg-slate-800 text-emerald-300 font-mono text-[10px]">${boost} ms</span>
              </div>
              <button type="button" onclick="removeGameHudRule(${idx})" class="w-6 h-6 rounded bg-rose-950/70 hover:bg-rose-600 text-rose-300 hover:text-white text-xs cursor-pointer flex-shrink-0">✕</button>
            </div>`;
        }).join('');

    const recBtnCls = isRec
      ? 'px-4 py-2 rounded-xl bg-rose-600 hover:bg-rose-500 text-white font-bold text-xs cursor-pointer'
      : 'px-4 py-2 rounded-xl bg-cyan-600 hover:bg-cyan-500 text-white font-bold text-xs cursor-pointer';
    const recBtnText = isRec
      ? (isEn() ? `⏹️ Stop Recording (${sampleCount})` : `⏹️ Kaydı Durdur (${sampleCount})`)
      : (isEn() ? '🔴 Start CSV Recording' : '🔴 CSV Kaydını Başlat');

    container.innerHTML = `
      <div class="space-y-3 text-xs">
        <div class="p-3.5 rounded-xl bg-slate-900/70 border border-slate-800 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
          <div>
            <span class="font-bold text-white block">${isEn() ? '⏱️ Sensor Polling Rate' : '⏱️ Sensör Okuma Hızı'}</span>
            <span class="text-[11px] text-slate-400">${isEn() ? 'Controls how often hardware sensors refresh (stored in config.json).' : 'Donanım sensörlerinin yenilenme sıklığı (config.json içinde saklanır).'}</span>
          </div>
          <div class="flex items-center gap-1.5 flex-wrap">${pollBtns}</div>
        </div>

        <div class="p-3.5 rounded-xl bg-slate-900/70 border border-slate-800 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
          <div>
            <span class="font-bold text-white block">${isEn() ? '🌡️ System Tray Icon Mode' : '🌡️ Sistem Tepsisi İkonu Modu'}</span>
            <span class="text-[11px] text-slate-400">${isEn() ? 'Show live color-coded CPU or GPU °C directly on the taskbar tray.' : 'Görev çubuğu tepsisinde canlı renkli CPU veya GPU °C değeri gösterir.'}</span>
          </div>
          <div class="flex items-center gap-1.5 flex-wrap">${trayBtns}</div>
        </div>

        <div class="p-3.5 rounded-xl bg-slate-900/70 border border-slate-800 space-y-2.5">
          <div>
            <span class="font-bold text-white block">${isEn() ? '🎮 Game / App Auto-HUD & Polling' : '🎮 Oyun / Uygulama Otomatik HUD & Hız'}</span>
            <span class="text-[11px] text-slate-400">${isEn() ? 'Auto-open a pinned HUD overlay and boost refresh rate when a matched .exe runs.' : 'Eşleşen bir .exe çalıştığında HUD penceresini otomatik açıp sabitleyin ve okuma hızını artırın.'}</span>
          </div>
          <div class="space-y-1.5">${rulesHtml}</div>
          <div class="grid grid-cols-1 sm:grid-cols-4 gap-2 pt-1">
            <input type="text" id="game-hud-proc-input" placeholder="${isEn() ? 'Process (e.g. cs2.exe)' : 'Süreç (ör: cs2.exe)'}" class="bg-slate-950 border border-slate-700 rounded-lg px-2.5 py-1.5 text-xs text-white placeholder-slate-500 font-mono">
            <select id="game-hud-dash-select" class="bg-slate-950 border border-slate-700 rounded-lg px-2.5 py-1.5 text-xs text-white">${dashOptions}</select>
            <select id="game-hud-poll-select" class="bg-slate-950 border border-slate-700 rounded-lg px-2.5 py-1.5 text-xs text-white">
              <option value="500">500 ms</option>
              <option value="1000">${isEn() ? '1 sec' : '1 sn'}</option>
            </select>
            <button type="button" onclick="addGameHudRule()" class="px-3 py-1.5 rounded-lg bg-cyan-600 hover:bg-cyan-500 text-white font-bold text-xs cursor-pointer">+ ${isEn() ? 'Add Rule' : 'Kural Ekle'}</button>
          </div>
        </div>

        <div class="p-3.5 rounded-xl bg-slate-900/70 border border-slate-800 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
          <div>
            <span class="font-bold text-white block">${isEn() ? '📄 CSV Telemetry Logger' : '📄 CSV Telemetri Kaydı'}</span>
            <span class="text-[11px] text-slate-400">${isEn() ? 'Logs timestamped CPU, GPU, RAM, network and ping metrics to CSV.' : 'CPU, GPU, RAM, ağ ve ping verilerini zaman damgalı CSV dosyasına kaydeder.'}</span>
          </div>
          <button type="button" onclick="toggleCorePulseCsvLogging()" class="${recBtnCls}">${recBtnText}</button>
        </div>

        <div class="p-3.5 rounded-xl bg-slate-900/70 border border-slate-800 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
          <div>
            <span class="font-bold text-white block">${isEn() ? '📊 Session Peak Values & Summary' : '📊 Oturum Tepe Değerleri & Özet Rapor'}</span>
            <span class="text-[11px] text-slate-400">${isEn() ? 'Copy Markdown hardware report or clear session peak records.' : 'Markdown donanım özetini panoya kopyalayın veya oturum tepe değerlerini sıfırlayın.'}</span>
          </div>
          <div class="flex items-center gap-2">
            <button type="button" onclick="copySessionSummary()" class="px-3.5 py-2 rounded-xl bg-slate-800 hover:bg-cyan-700 border border-slate-700 text-emerald-300 font-semibold text-xs cursor-pointer">
              📋 ${isEn() ? 'Copy Summary' : 'Özeti Kopyala'}
            </button>
            <button type="button" onclick="resetSessionPeaks()" class="px-3.5 py-2 rounded-xl bg-slate-800 hover:bg-slate-700 border border-slate-700 text-cyan-300 font-semibold text-xs cursor-pointer">
              ↺ ${isEn() ? 'Reset Peaks' : 'Tepeleri Sıfırla'}
            </button>
          </div>
        </div>

        ${ctCount > 0 ? `
        <div class="p-3.5 rounded-xl bg-amber-950/30 border border-amber-500/40 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
          <div>
            <span class="font-bold text-amber-300 block">👻 ${isEn() ? `Click-Through Overlays Active (${ctCount})` : `Tıklama Geçirgen Overlay Açık (${ctCount})`}</span>
            <span class="text-[11px] text-slate-300">${isEn() ? 'Restore normal mouse interaction to all ghost HUD windows.' : 'Tüm oyun içi saydam HUD pencerelerinin tıklama kilidini açar.'}</span>
          </div>
          <button type="button" onclick="unlockClickThroughOverlays()" class="px-4 py-2 rounded-xl bg-amber-600 hover:bg-amber-500 text-white font-bold text-xs cursor-pointer">
            🔓 ${isEn() ? 'Unlock Overlays' : 'Overlay Kilidini Aç'}
          </button>
        </div>` : ''}

        <div class="p-3.5 rounded-xl bg-slate-900/70 border border-slate-800 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
          <div>
            <span class="font-bold text-white block">${isEn() ? '💾 Profile Export / Import' : '💾 Profil Dışa / İçe Aktar'}</span>
            <span class="text-[11px] text-slate-400">${isEn() ? 'Backup or restore card layout, custom max limits, alerts and HUD dashboards.' : 'Kart düzeni, özel max limitler, uyarılar ve özel HUD şablonlarını yedekleyin.'}</span>
          </div>
          <div class="flex items-center gap-2">
            <button type="button" onclick="exportCorePulseProfile()" class="px-3.5 py-2 rounded-xl bg-slate-800 hover:bg-cyan-700 border border-slate-700 text-white font-semibold text-xs cursor-pointer">
              📤 ${isEn() ? 'Export JSON' : 'Dışa Aktar'}
            </button>
            <button type="button" onclick="importCorePulseProfile()" class="px-3.5 py-2 rounded-xl bg-slate-800 hover:bg-emerald-700 border border-slate-700 text-white font-semibold text-xs cursor-pointer">
              📥 ${isEn() ? 'Import JSON' : 'İçe Aktar'}
            </button>
          </div>
        </div>
      </div>
    `;
  };

  window.setCorePulsePollingInterval = function (intervalMs) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action: 'setPollingInterval', intervalMs });
    }
  };

  window.toggleCorePulseCsvLogging = function () {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action: 'toggleCsvLogging' });
    }
  };

  window.unlockClickThroughOverlays = function () {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action: 'unlockClickThroughHuds' });
    }
  };

  window.setCorePulseTrayIconMode = function (mode) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action: 'setTrayIconMode', mode });
    }
  };

  window.addGameHudRule = function () {
    const procEl = document.getElementById('game-hud-proc-input');
    const dashEl = document.getElementById('game-hud-dash-select');
    const pollEl = document.getElementById('game-hud-poll-select');
    const proc = procEl ? procEl.value.trim() : '';
    const dashId = dashEl ? dashEl.value : '';
    const boostMs = pollEl ? (parseInt(pollEl.value, 10) || 500) : 500;
    if (!proc || !dashId) {
      if (typeof showToast === 'function') {
        showToast(isEn() ? 'Enter process name and select a HUD.' : 'Süreç adı girip bir HUD seçin.');
      }
      return;
    }
    const existing = Array.isArray(window.corePulseMetaState.gameHudRules) ? [...window.corePulseMetaState.gameHudRules] : [];
    const normalized = existing.map(r => ({
      processName: r.ProcessName || r.processName || '',
      dashboardId: r.DashboardId || r.dashboardId || '',
      boostPollingMs: r.BoostPollingMs || r.boostPollingMs || 500,
      enabled: r.Enabled !== undefined ? Boolean(r.Enabled) : (r.enabled !== undefined ? Boolean(r.enabled) : true)
    }));
    normalized.push({ processName: proc, dashboardId: dashId, boostPollingMs: boostMs, enabled: true });
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action: 'saveGameHudRules', rules: normalized });
    }
    if (procEl) procEl.value = '';
  };

  window.removeGameHudRule = function (idx) {
    const existing = Array.isArray(window.corePulseMetaState.gameHudRules) ? [...window.corePulseMetaState.gameHudRules] : [];
    existing.splice(idx, 1);
    const normalized = existing.map(r => ({
      processName: r.ProcessName || r.processName || '',
      dashboardId: r.DashboardId || r.dashboardId || '',
      boostPollingMs: r.BoostPollingMs || r.boostPollingMs || 500,
      enabled: r.Enabled !== undefined ? Boolean(r.Enabled) : (r.enabled !== undefined ? Boolean(r.enabled) : true)
    }));
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action: 'saveGameHudRules', rules: normalized });
    }
  };

  window.triggerAutoGameHud = function (dashId, shouldOpen) {
    if (!dashId) return;
    const winRef = typeof activePopoutWindows !== 'undefined' ? activePopoutWindows[dashId] : null;
    if (shouldOpen) {
      if (!winRef || winRef.closed) {
        if (typeof openPopoutWindow === 'function') openPopoutWindow(dashId, { autoPin: true });
      }
    } else if (winRef && !winRef.closed) {
      try { winRef.close(); } catch (e) { }
    }
  };

  // ==================== 6. TOP PROCESSES MODAL & SESSION SUMMARY ====================
  let activeTopProcTab = 'cpu';
  let topProcPollTimer = null;
  let lastTopProcData = null;

  function fetchTopProcesses() {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action: 'getTopProcesses' });
    }
  }

  window.openTopProcessesModal = function (initialTab) {
    const modal = document.getElementById('top-processes-modal');
    if (!modal) return;
    activeTopProcTab = initialTab === 'ram' ? 'ram' : 'cpu';
    updateTopProcTabUi();
    modal.classList.remove('hidden');
    fetchTopProcesses();
    if (topProcPollTimer) clearInterval(topProcPollTimer);
    topProcPollTimer = setInterval(fetchTopProcesses, 2000);
  };

  window.closeTopProcessesModal = function () {
    const modal = document.getElementById('top-processes-modal');
    if (modal) modal.classList.add('hidden');
    if (topProcPollTimer) {
      clearInterval(topProcPollTimer);
      topProcPollTimer = null;
    }
  };

  window.switchTopProcessesTab = function (tab) {
    activeTopProcTab = tab === 'ram' ? 'ram' : 'cpu';
    updateTopProcTabUi();
    if (lastTopProcData) renderTopProcessesList();
  };

  function updateTopProcTabUi() {
    const cpuBtn = document.getElementById('top-proc-tab-cpu');
    const ramBtn = document.getElementById('top-proc-tab-ram');
    if (cpuBtn) {
      cpuBtn.className = activeTopProcTab === 'cpu'
        ? 'px-3 py-1.5 rounded-lg bg-cyan-600 text-white font-bold text-xs cursor-pointer'
        : 'px-3 py-1.5 rounded-lg bg-slate-800 text-slate-300 text-xs cursor-pointer';
    }
    if (ramBtn) {
      ramBtn.className = activeTopProcTab === 'ram'
        ? 'px-3 py-1.5 rounded-lg bg-cyan-600 text-white font-bold text-xs cursor-pointer'
        : 'px-3 py-1.5 rounded-lg bg-slate-800 text-slate-300 text-xs cursor-pointer';
    }
  }

  window.renderTopProcessesData = function (data) {
    if (!data) return;
    lastTopProcData = data;
    renderTopProcessesList();
  };

  function renderTopProcessesList() {
    const listEl = document.getElementById('top-processes-list');
    const subEl = document.getElementById('top-proc-modal-sub');
    if (!listEl || !lastTopProcData) return;

    const totalProcs = lastTopProcData.TotalProcesses ?? lastTopProcData.totalProcesses ?? 0;
    if (subEl) {
      subEl.textContent = isEn()
        ? `Live refresh (2s) • ${totalProcs} processes`
        : `Canlı yenilenir (2 sn) • ${totalProcs} süreç`;
    }

    const rawList = activeTopProcTab === 'ram'
      ? (lastTopProcData.TopRam || lastTopProcData.topRam || [])
      : (lastTopProcData.TopCpu || lastTopProcData.topCpu || []);

    if (!rawList.length) {
      listEl.innerHTML = `<div class="text-slate-500 text-center py-4">${isEn() ? 'Collecting process metrics...' : 'Süreç verileri toplanıyor...'}</div>`;
      return;
    }

    listEl.innerHTML = rawList.map((item, idx) => {
      const name = item.Name || item.name || '—';
      const cpu = Number(item.CpuPercent ?? item.cpuPercent ?? 0);
      const ramMb = Number(item.RamMb ?? item.ramMb ?? 0);
      const cnt = Number(item.InstanceCount ?? item.instanceCount ?? 1);
      const ramStr = ramMb >= 1024 ? `${(ramMb / 1024).toFixed(2)} GB` : `${Math.round(ramMb)} MB`;
      const primary = activeTopProcTab === 'ram' ? ramStr : `%${cpu.toFixed(1)}`;
      const secondary = activeTopProcTab === 'ram' ? `CPU %${cpu.toFixed(1)}` : ramStr;
      const barPct = activeTopProcTab === 'ram'
        ? Math.min(100, Math.max(4, (ramMb / Math.max(1024, (rawList[0].RamMb ?? rawList[0].ramMb ?? 1024))) * 100))
        : Math.min(100, Math.max(2, cpu));
      return `
        <div class="p-2.5 rounded-xl bg-slate-900/70 border border-slate-800 space-y-1.5">
          <div class="flex items-center justify-between gap-2">
            <div class="flex items-center gap-2 min-w-0">
              <span class="w-5 h-5 rounded-md bg-slate-800 text-cyan-400 font-bold flex items-center justify-center text-[10px] flex-shrink-0">${idx + 1}</span>
              <span class="text-white font-semibold truncate font-sans">${window.escapeHtml(name)}</span>
              ${cnt > 1 ? `<span class="text-[10px] text-slate-400 font-mono">(${cnt}x)</span>` : ''}
            </div>
            <div class="flex items-center gap-2.5 flex-shrink-0">
              <span class="text-[11px] text-slate-400">${secondary}</span>
              <span class="text-cyan-300 font-bold">${primary}</span>
            </div>
          </div>
          <div class="w-full h-1 bg-slate-800 rounded-full overflow-hidden">
            <div class="h-full bg-gradient-to-r from-cyan-500 to-emerald-400 rounded-full" style="width:${barPct.toFixed(0)}%;"></div>
          </div>
        </div>
      `;
    }).join('');
  }

  window.copySessionSummary = function () {
    const tMap = window.lastLiveTelemetryMap || {};
    const val = k => {
      const it = tMap[k];
      if (!it) return '—';
      const v = it.Value !== undefined ? it.Value : (it.value !== undefined ? it.value : '—');
      const u = it.Unit !== undefined ? it.Unit : (it.unit !== undefined ? it.unit : '');
      return v === '—' || v === '--' ? '—' : (u ? `${v} ${u}` : `${v}`);
    };
    const pk = (k, unit) => {
      const p = TRACKED_PEAKS[k];
      if (!p) return '—';
      return `${formatPeakNum(p.min, unit)} / ${formatPeakNum(p.max, unit)}`;
    };

    const lines = [
      `## CorePulse v1.5.1 — ${isEn() ? 'Session Telemetry Summary' : 'Oturum Telemetri Özeti'}`,
      `- **CPU:** ${val('hw_cpu_name')} | ${val('cpu_temp')} | ${val('cpu_usage')} | ${val('cpu_clock')} | ${val('cpu_power')} (Peak: ${pk('cpu_temp', '°C')} / ${pk('cpu_power', 'W')})`,
      `- **GPU:** ${val('hw_gpu_name')} | ${val('gpu_temp')} | ${val('gpu_usage')} | ${val('gpu_power')} (Peak: ${pk('gpu_temp', '°C')} / ${pk('gpu_power', 'W')})`,
      `- **RAM:** ${val('hw_ram_name')} | ${val('ram_used')} / ${val('ram_usage')} | ${val('ram_temp')}`,
      `- **Timestamp:** ${new Date().toLocaleString()}`
    ];

    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action: 'copyToClipboard', text: lines.join('\n') });
    }
  };

  window.exportCorePulseProfile = function () {
    const payload = {
      schema: 'corepulse-profile-v1',
      version: '1.5.1',
      exportedAt: new Date().toISOString(),
      language: window.currentLang || 'tr',
      standardLayout: localStorage.getItem('corepulse_std_layout_v7') || null,
      customDashboards: localStorage.getItem('corepulse_custom_dashboards_v2') || null,
      customMaxMap: localStorage.getItem('corepulse_custom_max_v1') || null,
      cardAlerts: localStorage.getItem(ALERT_STORAGE_KEY) || null
    };
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action: 'exportProfile', json: JSON.stringify(payload, null, 2) });
    }
  };

  window.importCorePulseProfile = function () {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action: 'importProfile' });
    }
  };

  window.applyImportedProfile = function (rawJson) {
    try {
      const parsed = typeof rawJson === 'string' ? JSON.parse(rawJson) : rawJson;
      if (!parsed || typeof parsed !== 'object' || parsed.schema !== 'corepulse-profile-v1') {
        throw new Error(isEn() ? 'Invalid CorePulse profile file.' : 'Geçersiz CorePulse profil dosyası.');
      }
      if (parsed.standardLayout) localStorage.setItem('corepulse_std_layout_v7', parsed.standardLayout);
      if (parsed.customDashboards) {
        localStorage.setItem('corepulse_custom_dashboards_v2', parsed.customDashboards);
        try {
          const list = JSON.parse(parsed.customDashboards);
          if (Array.isArray(list) && typeof customDashboards !== 'undefined') {
            customDashboards.splice(0, customDashboards.length, ...list);
          }
        } catch (e) { }
      }
      if (parsed.customMaxMap) {
        localStorage.setItem('corepulse_custom_max_v1', parsed.customMaxMap);
        try {
          const parsedMax = JSON.parse(parsed.customMaxMap);
          if (parsedMax && typeof customMaxMap !== 'undefined') {
            Object.keys(customMaxMap).forEach(k => delete customMaxMap[k]);
            Object.assign(customMaxMap, parsedMax);
          }
        } catch (e) { }
      }
      if (parsed.cardAlerts) {
        localStorage.setItem(ALERT_STORAGE_KEY, parsed.cardAlerts);
        try { cardAlertsMap = JSON.parse(parsed.cardAlerts) || {}; } catch (e) { }
      }
      if (parsed.language && typeof window.applyLanguage === 'function') {
        window.applyLanguage(parsed.language);
        if (window.chrome && window.chrome.webview) {
          window.chrome.webview.postMessage({ action: 'setLanguage', lang: parsed.language });
        }
      }
      if (typeof loadPersistedStandardLayout === 'function') loadPersistedStandardLayout();
      if (typeof renderCustomDashboardsList === 'function') renderCustomDashboardsList();
      if (typeof showToast === 'function') {
        showToast(isEn() ? 'Profile imported successfully ✓' : 'Profil başarıyla içe aktarıldı ✓');
      }
    } catch (ex) {
      if (typeof showToast === 'function') {
        showToast(isEn() ? `Import failed: ${ex.message}` : `İçe aktarma hatası: ${ex.message}`);
      }
    }
  };

  // ==================== 6. HOOK INTO LIVE TELEMETRY & FOOTER META ====================
  const origApplyLiveTelemetry = window.applyLiveTelemetry;
  if (typeof origApplyLiveTelemetry === 'function') {
    window.applyLiveTelemetry = function (telemetryMap) {
      origApplyLiveTelemetry(telemetryMap);
      if (!telemetryMap) return;

      const getVal = k => {
        const item = telemetryMap[k];
        if (!item) return null;
        return item.Value !== undefined ? item.Value : (item.value !== undefined ? item.value : null);
      };
      const getPct = k => {
        const item = telemetryMap[k];
        if (!item) return undefined;
        return item.Percent !== undefined ? item.Percent : (item.percent !== undefined ? item.percent : undefined);
      };
      const getUnit = k => {
        const item = telemetryMap[k];
        if (!item) return '';
        return item.Unit !== undefined ? item.Unit : (item.unit !== undefined ? item.unit : '');
      };

      updateSessionPeaks(getVal, getUnit);
      evaluateCardAlerts(getVal);
      syncDynamicFans(getVal);
      syncDynamicStorageCards(getVal, getUnit, getPct);
      syncGpuFanPill(getVal, getPct);
      renderChartDetailModal();
    };
  }

  const origApplyLanguage = window.applyLanguage;
  if (typeof origApplyLanguage === 'function') {
    window.applyLanguage = function (lang) {
      origApplyLanguage(lang);
      const en = lang === 'en';

      for (let n = 3; n <= 6; n++) {
        const span = document.querySelector(`#card-storage-${n} span.uppercase.text-cyan-400`);
        if (span) span.textContent = en ? `Storage ${n}` : `Depolama ${n}`;
        const h2 = document.getElementById(`card-header-storage-${n}`);
        if (h2 && h2.dataset.userEdited !== '1' && /^Depolama Birimi|^Storage Unit/.test(h2.textContent.trim())) {
          h2.textContent = en ? `Storage Unit ${n}` : `Depolama Birimi ${n}`;
        }
      }

      const cfgSub = document.querySelector('#card-config-modal .border-b p');
      if (cfgSub) cfgSub.textContent = en ? 'Configure panel width and threshold alarm limits' : 'Panel genişliğini ve sesli uyarı limitlerini ayarlayın';
      const cfgGroups = document.querySelectorAll('#card-config-modal .space-y-3\\.5 > div');
      if (cfgGroups[0]) {
        const h = cfgGroups[0].querySelector(':scope > span');
        if (h) h.textContent = en ? 'Card Size (Width)' : 'Kart Boyutu (Genişlik)';
        const defB = cfgGroups[0].querySelector('button:first-child');
        if (defB) defB.textContent = en ? 'Default' : 'Varsayılan';
      }
      if (cfgGroups[1]) {
        const h = cfgGroups[1].querySelector(':scope > span');
        if (h) h.textContent = en ? 'Critical Threshold & Alert' : 'Kritik Eşik & Uyarı';
        const lim = cfgGroups[1].querySelector('.flex.items-center.justify-between > span');
        if (lim) lim.textContent = en ? 'Critical Threshold Limit:' : 'Kritik Eşik Sınırı:';
        const al = cfgGroups[1].querySelector('label > span');
        if (al) al.textContent = en ? '🔔 Sound Alarm at Critical Threshold' : '🔔 Kritik Eşikte Sesli Alarm';
      }
      const cfgCancel = document.querySelector('#card-config-modal .border-t button:first-child');
      const cfgSave = document.querySelector('#card-config-modal .border-t button:last-child');
      if (cfgCancel) cfgCancel.textContent = en ? 'Cancel' : 'İptal';
      if (cfgSave) cfgSave.textContent = en ? 'Save' : 'Kaydet';

      const dashModalSub = document.querySelector('#custom-dashboard-modal .border-b p');
      if (dashModalSub) dashModalSub.textContent = en ? 'Pick your hardware metrics and configure a standalone HUD window' : 'İstediğiniz donanım metriklerini seçip bağımsız pencere olarak yapılandırın';
      const dashTitle = document.getElementById('modal-dashboard-title');
      if (dashTitle && /^Yeni Özel Dashboard|^Create New Custom/.test(dashTitle.textContent.trim())) {
        dashTitle.textContent = en ? 'Create New Custom Dashboard' : 'Yeni Özel Dashboard Tanımla';
      }
      const dashCancel = document.querySelector('#custom-dashboard-modal .border-t button[onclick="closeCustomDashboardModal()"]');
      const dashSaveSpan = document.querySelector('#custom-dashboard-modal .border-t button[onclick="saveCustomDashboardForm()"] span:last-child');
      if (dashCancel) dashCancel.textContent = en ? 'Cancel' : 'Vazgeç';
      if (dashSaveSpan) dashSaveSpan.textContent = en ? 'Save Dashboard' : "Dashboard'u Kaydet";

      const procTitle = document.getElementById('top-proc-modal-title');
      if (procTitle) procTitle.textContent = en ? 'Top 5 Resource-Consuming Processes' : 'En Çok Kaynak Kullanan İlk 5 İşlem';
      const procSub = document.getElementById('top-proc-modal-sub');
      if (procSub && !lastTopProcData) procSub.textContent = en ? 'Live refresh (2s)' : 'Canlı yenilenir (2 sn)';
      if (lastTopProcData) renderTopProcessesList();

      const chartCopyBtn = document.querySelector('#chart-detail-modal button[onclick="copySessionSummary()"]');
      if (chartCopyBtn) chartCopyBtn.textContent = en ? '📋 Copy Summary' : '📋 Raporu Kopyala';
    };
  }

  const origUpdateFooterMeta = window.updateFooterMeta;
  if (typeof origUpdateFooterMeta === 'function') {
    window.updateFooterMeta = function (meta) {
      origUpdateFooterMeta(meta);
      if (!meta) return;

      window.corePulseMetaState = {
        pollingIntervalMs: meta.pollingIntervalMs || 1000,
        isCsvRecording: Boolean(meta.isCsvRecording),
        csvSampleCount: meta.csvSampleCount || 0,
        clickThroughCount: meta.clickThroughCount || 0,
        trayIconMode: meta.trayIconMode || 'logo',
        gameHudRules: Array.isArray(meta.gameHudRules) ? meta.gameHudRules : []
      };

      const recBtn = document.getElementById('btn-csv-rec-indicator');
      if (recBtn) {
        if (meta.isCsvRecording) {
          recBtn.classList.remove('hidden');
          recBtn.classList.add('inline-flex', 'is-recording');
          recBtn.textContent = `🔴 REC (${meta.csvSampleCount || 0})`;
        } else {
          recBtn.classList.add('hidden');
          recBtn.classList.remove('inline-flex', 'is-recording');
        }
      }

      const unlockBtn = document.getElementById('btn-unlock-overlay');
      if (unlockBtn) {
        if ((meta.clickThroughCount || 0) > 0) {
          unlockBtn.classList.remove('hidden');
          unlockBtn.classList.add('inline-flex');
          unlockBtn.textContent = isEn() ? `🔓 Unlock HUD (${meta.clickThroughCount})` : `🔓 HUD Kilidi (${meta.clickThroughCount})`;
        } else {
          unlockBtn.classList.add('hidden');
          unlockBtn.classList.remove('inline-flex');
        }
      }

      const gsModal = document.getElementById('global-settings-modal');
      const catalogContainer = document.getElementById('sensor-catalog-container');
      const activeEl = document.activeElement;
      const isEditingSettings = activeEl && catalogContainer && catalogContainer.contains(activeEl) &&
        (activeEl.tagName === 'INPUT' || activeEl.tagName === 'SELECT');

      if (gsModal && !gsModal.classList.contains('hidden') && currentActiveCategory === 'settings' && !isEditingSettings) {
        window.renderSettingsBackupTab(catalogContainer, document.getElementById('sensor-count-badge'));
      }
    };
  }

  window.addEventListener('DOMContentLoaded', () => {
    document.querySelectorAll('.sparkline-strip').forEach(strip => {
      const svg = strip.querySelector('svg[id^="spark-"]');
      if (!svg) return;
      const groupKey = svg.id.replace('spark-', '');
      strip.addEventListener('click', () => window.openChartDetailModal(groupKey));
    });

    const chartSvg = document.getElementById('chart-modal-svg');
    const chartTip = document.getElementById('chart-hover-tooltip');
    if (chartSvg && chartTip) {
      chartSvg.addEventListener('mousemove', e => {
        if (!activeChartGroupKey) return;
        const group = CHART_METRIC_GROUPS[activeChartGroupKey] || [];
        const activeMeta = group.find(g => g.key === activeChartSeriesKey) || group[0];
        if (!activeMeta || typeof SPARK_HISTORY === 'undefined') return;
        const arr = SPARK_HISTORY[activeMeta.key] || [];
        if (arr.length === 0) return;

        const rect = chartSvg.getBoundingClientRect();
        const relX = Math.max(0, Math.min(1, (e.clientX - rect.left) / Math.max(1, rect.width)));
        const idx = Math.min(arr.length - 1, Math.max(0, Math.round(relX * (arr.length - 1))));
        chartTip.textContent = `#${idx + 1}: ${formatPeakNum(arr[idx], activeMeta.unit)}`;
        chartTip.classList.remove('hidden');
      });
      chartSvg.addEventListener('mouseleave', () => {
        chartTip.classList.add('hidden');
      });
    }
  });
})();
