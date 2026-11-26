// Dashboard: departamentos com problemas ordenados por prioridade
const API = '/api/v1/catalog/departments';

const onlyEnabledEl = document.getElementById('onlyEnabled');
const priorityFilterEl = document.getElementById('priorityFilter');
const refreshBtn = document.getElementById('refresh');
const lastUpdatedEl = document.getElementById('lastUpdated');
const departmentsEl = document.getElementById('departments');
const deptTemplate = document.getElementById('deptTemplate');
const catTemplate = document.getElementById('catTemplate');
const problemTemplate = document.getElementById('problemTemplate');

// Priority order for sorting (urgent > high > normal > low)
const PRIORITY_ORDER = { urgent: 0, high: 1, normal: 2, low: 3 };
const PRIORITY_LABELS = { urgent: 'URGENT', high: 'HIGH', normal: 'NORMAL', low: 'LOW' };

async function load() {
    lastUpdatedEl.textContent = 'Carregando…';
    try {
        const res = await fetch(API, { headers: { 'Accept': 'application/json' } });
        if (!res.ok) throw new Error(`HTTP ${res.status}`);
        const data = await res.json();
        render(data.departments || []);
        lastUpdatedEl.textContent = `Atualizado em ${new Date().toLocaleTimeString('pt-BR')}`;
    } catch (err) {
        console.error(err);
        lastUpdatedEl.textContent = `Erro: ${err.message}`;
        departmentsEl.innerHTML = `<p style="color:var(--danger)">Falha ao carregar catálogo.</p>`;
    }
}

function render(departments) {
    const onlyEnabled = onlyEnabledEl.checked;
    const priorityFilter = priorityFilterEl.value;

    departmentsEl.innerHTML = '';

    for (const dept of departments) {
        if (onlyEnabled && dept.categories.every(c => !c.enabled)) continue;

        const deptEl = deptTemplate.content.firstElementChild.cloneNode(true);
        deptEl.dataset.deptCode = dept.code;

        deptEl.querySelector('.dept-name').textContent = dept.name;
        deptEl.querySelector('.dept-code').textContent = dept.code;

        const statusEl = deptEl.querySelector('.dept-status');
        statusEl.textContent = 'ATIVO';
        // All departments from API are active, but keep logic

        // Categories
        const catsEl = deptEl.querySelector('.categories');
        for (const cat of dept.categories) {
            if (onlyEnabled && !cat.enabled) continue;
            const catEl = catTemplate.content.firstElementChild.cloneNode(true);
            catEl.querySelector('.cat-code').textContent = cat.code;
            catEl.querySelector('.cat-name').textContent = cat.name;
            if (!cat.enabled) catEl.style.opacity = '0.5';
            catsEl.appendChild(catEl);
        }

        // Problems - filter and sort
        let problems = [...dept.problems];
        if (priorityFilter) {
            problems = problems.filter(p => getProblemPriority(p) === priorityFilter);
        }
        problems.sort((a, b) => {
            const pa = PRIORITY_ORDER[getProblemPriority(a)] ?? 99;
            const pb = PRIORITY_ORDER[getProblemPriority(b)] ?? 99;
            if (pa !== pb) return pa - pb;
            return (a.displayOrder ?? 0) - (b.displayOrder ?? 0);
        });

        const problemsEl = deptEl.querySelector('.problems');
        if (problems.length === 0) {
            problemsEl.innerHTML = '<p class="meta" style="padding:8px">Nenhum problema corresponde aos filtros.</p>';
        } else {
            for (const prob of problems) {
                const probEl = problemTemplate.content.firstElementChild.cloneNode(true);
                probEl.dataset.priority = getProblemPriority(prob);

                probEl.querySelector('.problem-name').textContent = prob.name;
                const prioEl = probEl.querySelector('.problem-priority');
                const prio = getProblemPriority(prob);
                prioEl.textContent = PRIORITY_LABELS[prio] || 'NORMAL';
                prioEl.classList.add(prio);
                probEl.querySelector('.problem-id').textContent = prob.problemId;

                probEl.querySelector('.problem-desc').textContent = prob.description || '—';
                probEl.querySelector('.synonyms-list').textContent = prob.synonyms?.join(', ') || '—';
                probEl.querySelector('.inclusions-list').textContent = prob.inclusions?.join(', ') || '—';
                probEl.querySelector('.exclusions-list').textContent = prob.exclusions?.join(', ') || '—';

                problemsEl.appendChild(probEl);
            }
        }

        departmentsEl.appendChild(deptEl);
    }
}

function getProblemPriority(prob) {
    // Infer priority from inclusions/exclusions keywords
    // Urgent: bloqueio total, crítico, urgente
    // High: erro, falha, recusado, negado
    // Low: dúvida, informação, como fazer
    const text = [
        prob.name,
        prob.description,
        ...(prob.inclusions || []),
        ...(prob.exclusions || []),
        ...(prob.synonyms || []),
        ...(prob.positiveExamples || []),
        ...(prob.negativeExamples || [])
    ].join(' ').toLowerCase();

    if (/(urgent|crítico|cr[íi]tico|bloqueio total|indisponível|paralisad|down|fora do ar)/.test(text)) return 'urgent';
    if (/(erro|falha|recusad|negad|não funciona|não consigo|travad|congelad|não processa)/.test(text)) return 'high';
    if (/(dúvida|como|informação|ajuda|explicar|entender)/.test(text)) return 'low';
    return 'normal';
}

// Event listeners
onlyEnabledEl.addEventListener('change', () => load());
priorityFilterEl.addEventListener('change', () => load());
refreshBtn.addEventListener('click', load);

// Initial load
load();