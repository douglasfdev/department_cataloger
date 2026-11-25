'use strict';

// Minimal, dependency-free chat simulator. All state is in memory only:
// no localStorage, sessionStorage, cookies or URL parameters.
(function () {
    const API = '/api/v1';

    const state = {
        subject: '',
        customerId: '',
        sourceMessageId: null,   // identity of the current intent (UUID per message)
        contactId: null,         // protocol returned by the server
        lastSequence: 0,
        pollTimer: null,
        polling: false,
        lastSnapshot: null
    };

    const el = (id) => document.getElementById(id);
    const messages = el('messages');
    const contentEl = el('content');
    const counterEl = el('counter');
    const contextEl = el('context');
    const summaryEl = el('summary');
    const timelineEl = el('timeline');
    const pollNoteEl = el('pollNote');

    // ---- helpers ----------------------------------------------------------------

    function uuid() {
        if (window.crypto && crypto.randomUUID) return crypto.randomUUID();
        return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c => {
            const r = Math.random() * 16 | 0;
            const v = c === 'x' ? r : (r & 0x3 | 0x8);
            return v.toString(16);
        });
    }

    // Development identity scheme. Never persisted. In production a real JWT would be used.
    function authHeaders() {
        return {
            'X-Dev-Subject': state.subject,
            'X-Dev-Roles': 'customer',
            'X-Dev-Customer': state.customerId
        };
    }

    function readIdentity() {
        const value = (el('identity').value || '').trim() || 'demo-user';
        state.subject = value;
        state.customerId = value;
    }

    function addMessage(text, kind) {
        const div = document.createElement('div');
        div.className = 'msg ' + (kind || '');
        div.textContent = text;           // text-only: never innerHTML
        messages.appendChild(div);
        messages.scrollTop = messages.scrollHeight;
        return div;
    }

    function setPollNote(text) { pollNoteEl.textContent = text || ''; }

    function clearObservation() {
        state.lastSequence = 0;
        state.lastSnapshot = null;
        timelineEl.innerHTML = '';
        summaryEl.hidden = true;
        pollNoteEl.textContent = '';
    }

    function clearSession() {
        stopPolling();
        state.sourceMessageId = null;
        state.contactId = null;
        clearObservation();
        messages.innerHTML = '';
        contentEl.value = '';
        counterEl.textContent = '0 / 10000';
    }

    // ---- context ----------------------------------------------------------------

    async function loadContext() {
        readIdentity();
        try {
            const res = await fetch(`${API}/simulator/context`, { headers: authHeaders(), cache: 'no-store' });
            if (res.status === 503) {
                const body = await safeJson(res);
                contextEl.textContent = 'Provider de IA real não configurado. ' +
                    (body && body.detail ? body.detail : 'Configure AI:Mode=OpenAiCompatible com endpoint e modelo.');
                setSendEnabled(false);
                return;
            }
            if (res.status === 401 || res.status === 403) {
                contextEl.textContent = 'Identidade de teste não autorizada.';
                setSendEnabled(false);
                return;
            }
            if (!res.ok) {
                contextEl.textContent = `Contexto indisponível (HTTP ${res.status}).`;
                setSendEnabled(false);
                return;
            }
            const ctx = await res.json();
            contextEl.textContent = `Sessão ${ctx.sessionSubject} · IA ${ctx.aiMode} · destino ${ctx.dispatchTarget} · somente dados sintéticos`;
            setSendEnabled(true);
        } catch (err) {
            contextEl.textContent = 'Não foi possível contatar a API.';
            setSendEnabled(false);
        }
    }

    async function safeJson(res) {
        try { return await res.json(); } catch { return null; }
    }

    function setSendEnabled(enabled) {
        el('send').disabled = !enabled;
    }

    // ---- sending ----------------------------------------------------------------

    async function send() {
        const content = contentEl.value;
        if (!content || !content.trim()) {
            addMessage('Escreva uma mensagem antes de enviar.', 'note');
            return;
        }
        if (content.length > 10000) {
            addMessage('A mensagem excede 10.000 caracteres.', 'note');
            return;
        }

        // New intent gets a fresh identity; a retry reuses the same one.
        if (!state.sourceMessageId) state.sourceMessageId = uuid();

        const sourceMessageId = state.sourceMessageId;
        addMessage(content, 'me');

        const pending = addMessage('enviando…', 'note');
        setSendEnabled(false);

        try {
            const res = await fetch(`${API}/contacts`, {
                method: 'POST',
                headers: Object.assign({ 'Content-Type': 'application/json' }, authHeaders()),
                body: JSON.stringify({ channel: 'simulator', sourceMessageId, content })
            });

            if (res.status === 202 || res.status === 200) {
                const body = await safeJson(res);
                state.contactId = body.id;
                pending.textContent = res.status === 200
                    ? 'aceito (replay idempotente)'
                    : 'aceito';
                contentEl.value = '';
                counterEl.textContent = '0 / 10000';
                clearObservation();
                showSummary();
                startPolling();
            } else if (res.status === 409) {
                pending.textContent = 'conflito: mesma identidade com conteúdo diferente. Novo envio criará outro contato.';
                state.sourceMessageId = null;
            } else if (res.status === 422) {
                pending.textContent = 'rejeitado: validação (422).';
                state.sourceMessageId = null;
            } else if (res.status === 413) {
                pending.textContent = 'rejeitado: corpo grande demais (413).';
                state.sourceMessageId = null;
            } else if (res.status === 401 || res.status === 403) {
                pending.textContent = 'não autorizado.';
                clearSession();
            } else {
                pending.textContent = `falha no envio (HTTP ${res.status}).`;
            }
        } catch (err) {
            // Transport failure: the message may or may not have been accepted.
            pending.textContent = 'aceite não confirmado (falha de rede). Repetir reutiliza a mesma identidade.';
        } finally {
            setSendEnabled(true);
        }
    }

    // ---- observation ------------------------------------------------------------

    function showSummary() {
        summaryEl.hidden = false;
        el('protocol').textContent = state.contactId || '—';
        el('reviewLink').href = state.contactId ? '/review/?contactId=' + encodeURIComponent(state.contactId) : '/review/';
    }

    function renderSnapshot(snap) {
        el('protocol').textContent = snap.contactId;
        el('bizStatus').textContent = snap.businessStatus;

        const c = snap.classification;
        el('proposal').textContent = c
            ? `${c.category}${c.priority ? ' · ' + c.priority : ''}${c.subject ? ' · ' + c.subject : ''}`
            : 'aguardando classificação';

        const d = snap.dispatch;
        el('delivery').textContent = d && d.status
            ? `dispatch ${d.status}${d.departmentCode ? ' → ' + d.departmentCode : ''}`
            : 'não confirmada';

        el('review').textContent = snap.review && snap.review.required ? 'requer revisão humana' : 'não pendente (origem na tela administrativa)';

        el('failure').textContent = snap.failure
            ? `${snap.failure.code}${snap.failure.safeReason ? ' (' + snap.failure.safeReason + ')' : ''}`
            : '—';

        appendOccurrences(snap.occurrences || []);
    }

    function appendOccurrences(occurrences) {
        for (const o of occurrences) {
            if (o.sequence <= state.lastSequence) continue;
            state.lastSequence = o.sequence;
            const li = document.createElement('li');
            if (o.kind === 'Failed' || o.kind === 'Interrupted') li.className = 'failed';
            else if (o.kind === 'ReviewRequired') li.className = 'review';
            else if (o.kind === 'DeliveryConfirmed' || o.kind === 'ApplyCompleted') li.className = 'ok';

            const seq = document.createElement('span');
            seq.className = 'seq';
            seq.textContent = '#' + o.sequence;

            const kind = document.createElement('span');
            kind.className = 'kind';
            kind.textContent = o.stage + ' · ' + o.kind;

            const extra = document.createElement('span');
            const bits = [];
            if (o.durationSeconds != null) bits.push(o.durationSeconds + 's');
            if (o.safeReasonCode) bits.push(o.safeReasonCode);
            extra.textContent = bits.join(' · ');

            li.append(seq, kind, extra);
            timelineEl.appendChild(li);
        }
        timelineEl.scrollTop = timelineEl.scrollHeight;
    }

    function isTerminal(status) {
        return status === 'forwarded' || status === 'failed' || status === 'pendingReview';
    }

    function startPolling() {
        stopPolling();
        state.polling = true;
        setPollNote('atualizando a cada 1s…');
        poll();
    }

    function stopPolling() {
        state.polling = false;
        if (state.pollTimer) clearTimeout(state.pollTimer);
        state.pollTimer = null;
    }

    async function poll() {
        if (!state.polling || !state.contactId) return;
        try {
            const res = await fetch(
                `${API}/contacts/${state.contactId}/observation?afterSequence=${state.lastSequence}&pageSize=200`,
                { headers: authHeaders(), cache: 'no-store' });

            if (res.status === 401 || res.status === 403) {
                stopPolling();
                clearSession();
                addMessage('sessão encerrada.', 'note');
                return;
            }
            if (res.status === 503) {
                setPollNote('atualização indisponível (serviço operacional). Mantendo último estado confirmado.');
            } else if (res.ok) {
                const snap = await safeJson(res);
                state.lastSnapshot = snap;
                renderSnapshot(snap);
                showSummary();
                setPollNote(isTerminal(snap.businessStatus) ? 'estado final alcançado.' : 'atualizando a cada 1s…');
                if (isTerminal(snap.businessStatus)) {
                    stopPolling();
                    return;
                }
            } else {
                setPollNote(`atualização indisponível (HTTP ${res.status}). Mantendo último estado.`);
            }
        } catch (err) {
            // Network loss: stop polling, keep the last confirmed state.
            stopPolling();
            setPollNote('atualização indisponível (rede). Mantendo último estado confirmado.');
            return;
        }

        if (state.polling) {
            state.pollTimer = setTimeout(poll, 1000);
        }
    }

    // ---- actions ----------------------------------------------------------------

    async function newContact() {
        stopPolling();
        state.sourceMessageId = null;
        state.contactId = null;
        clearObservation();
        addMessage('novo contato iniciado.', 'note');
    }

    async function lookupProtocol() {
        const id = window.prompt('Informe o protocolo (UUID) a consultar:');
        if (!id) return;
        state.contactId = id.trim();
        clearObservation();
        try {
            const res = await fetch(
                `${API}/contacts/${state.contactId}/observation?afterSequence=0&pageSize=200`,
                { headers: authHeaders(), cache: 'no-store' });
            if (res.status === 404) { setPollNote('protocolo não encontrado ou fora do seu escopo.'); return; }
            if (res.ok) {
                const snap = await safeJson(res);
                state.lastSnapshot = snap;
                renderSnapshot(snap);
                showSummary();
                if (!isTerminal(snap.businessStatus)) startPolling();
            } else {
                setPollNote(`consulta indisponível (HTTP ${res.status}).`);
            }
        } catch {
            setPollNote('consulta indisponível (rede).');
        }
    }

    function exitSession() {
        clearSession();
        addMessage('sessão encerrada e dados limpos.', 'note');
    }

    // ---- wiring -----------------------------------------------------------------

    contentEl.addEventListener('input', () => {
        counterEl.textContent = `${contentEl.value.length} / 10000`;
    });
    el('send').addEventListener('click', send);
    el('new').addEventListener('click', newContact);
    el('lookup').addEventListener('click', lookupProtocol);
    el('exit').addEventListener('click', exitSession);

    // Reconnect: perform an immediate GET without sending a new POST.
    window.addEventListener('online', () => {
        if (state.contactId && !state.polling) {
            setPollNote('reconectado; atualizando…');
            state.polling = true;
            poll();
        }
    });

    // Clear everything when the page is reloaded/left.
    window.addEventListener('pagehide', () => { stopPolling(); state.sourceMessageId = null; });

    loadContext();
    // Only the protocol travels between pages; credentials and content never enter the URL.
    const returnId = new URLSearchParams(location.search).get('contactId');
    if (returnId && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(returnId)) {
        state.contactId = returnId;
        showSummary();
        startPolling(); // owner checks remain enforced by observation API
    }
})();