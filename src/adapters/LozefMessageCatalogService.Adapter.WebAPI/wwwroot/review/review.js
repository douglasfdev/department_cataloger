'use strict';
(() => {
    const el = id => document.getElementById(id);
    const root = '/api/v1/operator/contact-reviews';
    let detail = null, etag = null, cursor = null, intent = null, busy = false, epoch = 0;
    const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
    const notice = text => { el('notice').textContent = text; };
    function headers() {
        if (el('mode').value === 'dev') return { 'X-Dev-Subject': el('operator').value.trim(), 'X-Dev-Roles': 'operator' };
        return { Authorization: 'Bearer ' + el('token').value.trim() };
    }
    async function request(url, options = {}) {
        const response = await fetch(url, { cache: 'no-store', credentials: 'omit', ...options,
            headers: { ...headers(), ...options.headers } });
        if (!response.ok) {
            const messages = {401:'Autenticação necessária.',403:'Acesso exclusivo de operador.',404:'Contato não encontrado.',
                409:'Conflito de estado ou operação. Atualize antes de uma nova decisão.',412:'Versão alterada. Atualize o contato e revise novamente.',
                428:'If-Match obrigatório. Atualize o contato.',422:'Campos inválidos ou categoria indisponível.'};
            const error = new Error(messages[response.status] || `API indisponível (HTTP ${response.status}).`);
            error.status = response.status;
            throw error;
        }
        return response;
    }
    function clear() {
        epoch++; detail = null; etag = null; intent = null; cursor = null;
        el('details').hidden = true; el('contacts').replaceChildren(); el('next').disabled = true;
        for (const id of ['original','analysis','decision']) el(id).textContent = '';
        renderEvidence(null);
        el('modal').close();
    }
    async function list(next = false) {
        const revision = epoch;
        try {
            const response = await request(`${root}?pendingOnly=${el('pending').checked}${next && cursor ? '&cursor=' + encodeURIComponent(cursor) : ''}`);
            const page = await response.json(); if (revision !== epoch) return;
            el('contacts').replaceChildren();
            for (const item of page.items) {
                const li = document.createElement('li'), button = document.createElement('button');
                button.textContent = `${item.id} · ${item.status} · ${item.subject || 'Sem assunto'}`;
                button.onclick = () => { el('contactId').value = item.id; load(); };
                li.append(button); el('contacts').append(li);
            }
            cursor = page.nextCursor; el('next').disabled = !cursor;
            notice(page.items.length ? 'Lista atualizada.' : 'Nenhum contato nesta página.');
        } catch (error) { notice(error.message); }
    }
    function renderEvidence(ai) {
        const evidence = ai?.evidence, items = [];
        const add = (label, value) => { const dt = document.createElement('dt'), dd = document.createElement('dd');
            dt.textContent = label; dd.textContent = String(value); items.push(dt, dd); };
        if (!evidence) add('Estado', ai ? 'Sem consulta de catálogo registrada (resultado legado ou anterior à indexação).' : 'Sem análise persistida.');
        else {
            add('Versão do catálogo', ai.catalogVersion || 'não informada');
            add('Revisão publicada', evidence.revisionId);
            add('Consultas de catálogo', `${evidence.searchCalls} (limite aplicado pelo servidor)`);
            add('Correspondências totais', evidence.totalMatches);
            add('Evidência truncada', evidence.truncated ? 'sim — não autoriza classificação automática' : 'não');
            add('IDs recuperados', evidence.retrievedProblemIds || 'nenhum');
            add('Trecho de prioridade', evidence.priorityQuote || 'não exigido (prioridade normal)');
        }
        add('Motivo / confiança', ai ? `${ai.reasonCode || 'não informado'} · ${ai.confidence ?? 'não informada'}` : 'não disponível');
        el('evidence').replaceChildren(...items);
    }
    async function load() {
        const id = el('contactId').value.trim();
        if (!guid.test(id)) { notice('Informe um protocolo UUID válido.'); return; }
        const revision = ++epoch;
        detail = null; etag = null; el('details').hidden = true;
        try {
            const response = await request(`${root}/${id}`), data = await response.json();
            if (revision !== epoch) return;
            detail = data; etag = response.headers.get('ETag'); intent = null;
            el('heading').textContent = `${data.id} · ${data.status}`;
            el('original').textContent = data.content;
            el('analysis').textContent = data.aiAnalysis ? JSON.stringify(data.aiAnalysis, null, 2)
                : 'Nenhuma análise de IA persistida disponível. Contato antigo, ainda não analisado ou sem resultado confirmado. Não é uma proposta vazia nem aprovação automática.';
            renderEvidence(data.aiAnalysis);
            el('decision').textContent = JSON.stringify({ category: data.category, priority: data.priority, subject: data.subject,
                source: data.classificationSource, humanDecisions: data.decisions }, null, 2);
            el('edit').disabled = data.status !== 'pendingReview' || !etag;
            el('details').hidden = false;
            el('back').href = '/simulator/?contactId=' + encodeURIComponent(data.id);
            history.replaceState(null, '', '?contactId=' + encodeURIComponent(data.id));
            notice('Contato atualizado. A consulta não chama a IA.');
        } catch (error) { notice(error.message); }
    }
    async function edit() {
        if (!detail || detail.status !== 'pendingReview') return;
        const revision = epoch;
        try {
            const categories = await (await request(root + '/categories')).json();
            if (revision !== epoch || !detail) return;
            lock(false);
            el('category').replaceChildren(new Option('Selecione', ''));
            for (const category of categories) el('category').add(new Option(category.code, category.code));
            const ai = detail.aiAnalysis;
            el('category').value = ai?.categoryCode || '';
            el('priority').value = ai?.priority || '';
            el('subject').value = ai?.subject || '';
            el('justification').value = ''; intent = null;
            el('modalNotice').textContent = ai ? 'Confira a proposta; valores ausentes devem ser preenchidos.' : 'Sem proposta persistida: preencha a decisão manualmente.';
            el('confirm').disabled = !categories.length;
            el('modal').showModal();
        } catch (error) { notice(error.message); }
    }
    function lock(value) {
        busy = value;
        for (const id of ['category','priority','subject','justification','cancel','confirm']) el(id).disabled = value;
    }
    el('reviewForm').onsubmit = async event => {
        event.preventDefault(); if (busy || !detail || !etag) return;
        // Freeze the entire request and original ETag on first submit. Network/server retries
        // reuse it verbatim, never the classifier operation ID, never a new UUID on double click.
        if (!intent) intent = { id: detail.id, etag, body: JSON.stringify({ operationId: crypto.randomUUID(),
            category: el('category').value, priority: el('priority').value, subject: el('subject').value.trim(),
            justification: el('justification').value.trim() }) };
        lock(true);
        try {
            await request(`/api/v1/contacts/${intent.id}/review`, { method: 'POST', headers: {
                'Content-Type':'application/json', 'If-Match':intent.etag }, body: intent.body });
            el('modal').close(); intent = null; await load();
            notice('Decisão confirmada. Despacho solicitado; entrega ainda não confirmada.');
        } catch (error) {
            el('modalNotice').textContent = error.message;
            if ([409,412,428].includes(error.status)) {
                el('modal').close(); intent = null; el('edit').disabled = true;
                notice(error.message + ' Use Atualizar contato.');
            } else if (error.status && error.status < 500) intent = null;
            else el('modalNotice').textContent += ' Resultado incerto: confirmar novamente repete exatamente a mesma operação. Cancele e consulte antes de iniciar outra decisão.';
        } finally {
            lock(false);
            if (intent) for (const id of ['category','priority','subject','justification']) el(id).disabled = true;
        }
    };
    el('modal').addEventListener('cancel', event => { if (busy) event.preventDefault(); });
    el('cancel').onclick = () => { el('modal').close(); intent = null; };
    el('connect').onclick = async () => { clear(); await list(); if (el('contactId').value) await load(); };
    el('logout').onclick = () => { clear(); el('token').value = ''; el('operator').value = ''; notice('Sessão limpa.'); };
    for (const id of ['mode','token','operator']) el(id).addEventListener('change', clear);
    el('list').onclick = () => list(); el('next').onclick = () => list(true);
    el('lookup').onsubmit = event => { event.preventDefault(); load(); };
    el('refresh').onclick = load; el('edit').onclick = edit;
    const initial = new URLSearchParams(location.search).get('contactId');
    if (initial && guid.test(initial)) el('contactId').value = initial;
    window.addEventListener('pagehide', () => { clear(); el('token').value = ''; el('operator').value = ''; });
})();
