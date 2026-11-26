// AI Classification Metrics Dashboard
const SUMMARY_API = '/api/v1/metrics/ai/classification/summary';
const FULL_API = '/api/v1/metrics/ai/classification';

const fromDateEl = document.getElementById('fromDate');
const toDateEl = document.getElementById('toDate');
const presetEl = document.getElementById('preset');
const refreshBtn = document.getElementById('refresh');
const lastUpdatedEl = document.getElementById('lastUpdated');

// KPI elements
const kpiTotal = document.getElementById('kpiTotal');
const kpiClassified = document.getElementById('kpiClassified');
const kpiAuto = document.getElementById('kpiAuto');
const kpiAutoRate = document.getElementById('kpiAutoRate');
const kpiReview = document.getElementById('kpiReview');
const kpiReviewRate = document.getElementById('kpiReviewRate');
const kpiGap = document.getElementById('kpiGap');
const kpiGapRate = document.getElementById('kpiGapRate');
const kpiAvgTime = document.getElementById('kpiAvgTime');

// Tables
const deptTbody = document.querySelector('#deptTable tbody');
const reasonTbody = document.querySelector('#reasonTable tbody');
const catalogTbody = document.querySelector('#catalogTable tbody');

// Confidence bars
const confBars = document.getElementById('confidenceBars');
const conf0_50 = document.getElementById('conf0_50');
const conf50_65 = document.getElementById('conf50_65');
const conf65_80 = document.getElementById('conf65_80');
const conf80_90 = document.getElementById('conf80_90');
const conf90_100 = document.getElementById('conf90_100');

function setDateRange(preset) {
    const now = new Date();
    const to = new Date(now.getTime() - now.getTimezoneOffset() * 60000);
    let from = new Date(to);

    switch (preset) {
        case '1h': from.setHours(from.getHours() - 1); break;
        case '6h': from.setHours(from.getHours() - 6); break;
        case '24h': from.setDate(from.getDate() - 1); break;
        case '7d': from.setDate(from.getDate() - 7); break;
        case '30d': from.setDate(from.getDate() - 30); break;
    }

    toDateEl.value = to.toISOString().slice(0, 16);
    fromDateEl.value = from.toISOString().slice(0, 16);
}

function formatNumber(n) {
    return n.toLocaleString('pt-BR');
}

function formatPercent(n) {
    return (n * 100).toFixed(1) + '%';
}

function formatTime(seconds) {
    if (seconds < 60) return seconds.toFixed(1) + 's';
    return (seconds / 60).toFixed(1) + 'm';
}

function getRateClass(rate) {
    if (rate >= 0.8) return '';
    if (rate >= 0.5) return 'low';
    return 'very-low';
}

async function loadMetrics() {
    const from = fromDateEl.value ? new Date(fromDateEl.value).toISOString() : undefined;
    const to = toDateEl.value ? new Date(toDateEl.value).toISOString() : undefined;
    
    const params = new URLSearchParams();
    if (from) params.set('from', from);
    if (to) params.set('to', to);
    
    lastUpdatedEl.textContent = 'Carregando…';
    
    try {
        const res = await fetch(`${SUMMARY_API}?${params}`, { headers: { 'Accept': 'application/json' } });
        if (!res.ok) throw new Error(`HTTP ${res.status}`);
        const data = await res.json();
        renderSummary(data);
        
        // Also load full metrics for detailed tables
        const fullRes = await fetch(`${FULL_API}?${params}`, { headers: { 'Accept': 'application/json' } });
        if (fullRes.ok) {
            const fullData = await fullRes.json();
            renderFull(fullData);
        }
        
        lastUpdatedEl.textContent = `Atualizado em ${new Date().toLocaleTimeString('pt-BR')}`;
    } catch (err) {
        console.error(err);
        lastUpdatedEl.textContent = `Erro: ${err.message}`;
    }
}

function renderSummary(data) {
    kpiTotal.textContent = formatNumber(data.totalContacts);
    kpiClassified.textContent = formatNumber(data.classifiedContacts);
    kpiAuto.textContent = formatNumber(data.autoRoutedContacts);
    kpiAutoRate.textContent = formatPercent(data.autoRouteRate);
    kpiReview.textContent = formatNumber(data.reviewContacts);
    kpiReviewRate.textContent = formatPercent(data.reviewRate);
    kpiGap.textContent = formatNumber(data.catalogGapContacts);
    kpiGapRate.textContent = formatPercent(data.catalogGapContacts / (data.classifiedContacts || 1));
    kpiAvgTime.textContent = formatTime(data.averageClassificationTimeSeconds);

    // Department table (top 5)
    deptTbody.innerHTML = '';
    for (const d of data.topDepartments) {
        const tr = document.createElement('tr');
        tr.innerHTML = `
            <td>${d.departmentCode}</td>
            <td>${formatNumber(d.totalContacts)}</td>
            <td>${formatNumber(d.autoRouted)}</td>
            <td>${formatNumber(d.reviewRequired)}</td>
            <td class="rate ${getRateClass(d.autoRouteRate)}">${formatPercent(d.autoRouteRate)}</td>
        `;
        deptTbody.appendChild(tr);
    }

    // Reason code table (top 5)
    reasonTbody.innerHTML = '';
    const totalReasons = data.topReasonCodes.reduce((sum, r) => sum + r.count, 0);
    for (const r of data.topReasonCodes) {
        const tr = document.createElement('tr');
        tr.innerHTML = `
            <td>${r.reasonCode}</td>
            <td>${formatNumber(r.count)}</td>
            <td>${totalReasons > 0 ? formatPercent(r.count / totalReasons) : '0%'}</td>
        `;
        reasonTbody.appendChild(tr);
    }
}

function renderFull(data) {
    // Confidence distribution bars
    const total = data.confidenceDistribution.count0_50 + data.confidenceDistribution.count50_65 +
                  data.confidenceDistribution.count65_80 + data.confidenceDistribution.count80_90 +
                  data.confidenceDistribution.count90_100;
    
    const buckets = [
        { id: '0_50', count: data.confidenceDistribution.count0_50, color: 'var(--danger)' },
        { id: '50_65', count: data.confidenceDistribution.count50_65, color: 'var(--warn)' },
        { id: '65_80', count: data.confidenceDistribution.count65_80, color: '#4fd1c5' },
        { id: '80_90', count: data.confidenceDistribution.count80_90, color: '#63b3ed' },
        { id: '90_100', count: data.confidenceDistribution.count90_100, color: 'var(--ok)' }
    ];

    confBars.innerHTML = '';
    for (const b of buckets) {
        const pct = total > 0 ? (b.count / total) * 100 : 0;
        const div = document.createElement('div');
        div.className = 'conf-bar';
        div.innerHTML = `
            <span class="conf-bar-label">${b.id.replace('_', '-')}%</span>
            <div class="conf-bar-track">
                <div class="conf-bar-fill" style="width: ${pct}%; background: ${b.color}"></div>
            </div>
            <span class="conf-bar-value">${formatNumber(b.count)}</span>
        `;
        confBars.appendChild(div);
    }

    conf0_50.textContent = formatNumber(data.confidenceDistribution.count0_50);
    conf50_65.textContent = formatNumber(data.confidenceDistribution.count50_65);
    conf65_80.textContent = formatNumber(data.confidenceDistribution.count65_80);
    conf80_90.textContent = formatNumber(data.confidenceDistribution.count80_90);
    conf90_100.textContent = formatNumber(data.confidenceDistribution.count90_100);

    // Catalog version table
    catalogTbody.innerHTML = '';
    for (const c of data.byCatalogVersion) {
        const tr = document.createElement('tr');
        tr.innerHTML = `
            <td>${c.catalogVersion}</td>
            <td>${formatNumber(c.count)}</td>
        `;
        catalogTbody.appendChild(tr);
    }
}

// Event listeners
presetEl.addEventListener('change', (e) => {
    setDateRange(e.target.value);
    loadMetrics();
});

refreshBtn.addEventListener('click', loadMetrics);

// Initialize with preset
setDateRange(presetEl.value);
loadMetrics();

// Auto-refresh every 30 seconds
setInterval(loadMetrics, 30000);