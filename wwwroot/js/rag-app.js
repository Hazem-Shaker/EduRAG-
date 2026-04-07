(function () {
    'use strict';

    function renderMarkdownIn(el) {
        if (!el || el.getAttribute('data-md-rendered')) return;
        if (typeof marked === 'undefined' || typeof DOMPurify === 'undefined') return;

        marked.setOptions({ gfm: true, breaks: true });
        var src = el.textContent || '';
        var html = typeof marked.parse === 'function' ? marked.parse(src) : String(marked(src));
        el.innerHTML = DOMPurify.sanitize(html, { USE_PROFILES: { html: true } });
        el.setAttribute('data-md-rendered', '1');
        el.classList.add('md-prose');
    }

    function appendUserBubble(messagesEl, content) {
        var wrap = document.createElement('div');
        wrap.className = 'mb-4 text-end';

        var bubble = document.createElement('div');
        bubble.className = 'es-msg-user d-inline-block text-start';
        bubble.textContent = content;

        var label = document.createElement('div');
        label.className = 'es-msg-label';
        label.textContent = 'user';

        wrap.appendChild(bubble);
        wrap.appendChild(label);
        messagesEl.appendChild(wrap);
        messagesEl.scrollTop = messagesEl.scrollHeight;
    }

    function formatSimilarityLine(percents) {
        if (!percents || percents.length === 0) return '';
        var parts = percents.slice(0, 8).map(function (p) {
            return typeof p === 'number' ? p + '%' : p;
        });
        var tail = percents.length > 8 ? ' · …' : '';
        return 'Retrieved chunks (cosine similarity): ' + parts.join(' · ') + tail;
    }

    function appendAssistantBubble(messagesEl, content, similarityPercents) {
        var wrap = document.createElement('div');
        wrap.className = 'mb-4 text-start';

        var bubble = document.createElement('div');
        bubble.className = 'es-msg-assistant md-assistant d-inline-block text-start';
        bubble.textContent = content;
        renderMarkdownIn(bubble);

        var sim = null;
        if (similarityPercents && similarityPercents.length > 0) {
            sim = document.createElement('div');
            sim.className = 'es-msg-similarity';
            sim.textContent = formatSimilarityLine(similarityPercents);
            sim.setAttribute('role', 'note');
        }

        var label = document.createElement('div');
        label.className = 'es-msg-label';
        label.textContent = 'assistant';

        wrap.appendChild(bubble);
        if (sim) wrap.appendChild(sim);
        wrap.appendChild(label);
        messagesEl.appendChild(wrap);
        messagesEl.scrollTop = messagesEl.scrollHeight;
    }

    function appendThinkingBubble(messagesEl) {
        removeThinkingBubble();
        var wrap = document.createElement('div');
        wrap.className = 'mb-4 text-start';
        wrap.id = 'rag-thinking-row';

        var bubble = document.createElement('div');
        bubble.className = 'es-msg-assistant es-rag-thinking-bubble';
        bubble.setAttribute('role', 'status');
        bubble.setAttribute('aria-live', 'polite');
        bubble.innerHTML =
            '<span class="es-rag-thinking-label">Thinking</span>' +
            '<span class="es-rag-thinking-dots" aria-hidden="true">' +
            '<span></span><span></span><span></span>' +
            '</span>';

        wrap.appendChild(bubble);
        messagesEl.appendChild(wrap);
        messagesEl.scrollTop = messagesEl.scrollHeight;
    }

    function removeThinkingBubble() {
        var row = document.getElementById('rag-thinking-row');
        if (row) row.remove();
    }

    window.RagApp = { renderMarkdownIn: renderMarkdownIn };

    document.addEventListener('DOMContentLoaded', function () {
        document.querySelectorAll('.md-assistant').forEach(renderMarkdownIn);

        var sidebar = document.getElementById('ragSidebar');
        if (sidebar && typeof bootstrap !== 'undefined' && bootstrap.Offcanvas) {
            sidebar.querySelectorAll('a.es-rag-sidebar-item, a.btn-primary').forEach(function (link) {
                link.addEventListener('click', function () {
                    var inst = bootstrap.Offcanvas.getInstance(sidebar);
                    if (inst) inst.hide();
                });
            });
        }

        var uploadForm = document.getElementById('rag-upload-form');
        if (uploadForm) {
            var dropZone = document.getElementById('rag-file-drop-zone');
            var fileInput = document.getElementById('rag-file-input');
            var fileChosen = document.getElementById('rag-file-chosen');

            function updateChosenFileName() {
                if (!fileChosen || !fileInput) return;
                if (fileInput.files && fileInput.files.length > 0) {
                    fileChosen.textContent = fileInput.files[0].name;
                    fileChosen.classList.remove('d-none');
                } else {
                    fileChosen.textContent = '';
                    fileChosen.classList.add('d-none');
                }
            }

            if (fileInput) fileInput.addEventListener('change', updateChosenFileName);

            if (dropZone && fileInput && typeof DataTransfer !== 'undefined') {
                function setDropActive(on) {
                    dropZone.classList.toggle('es-rag-file-drop-active', on);
                }

                ['dragenter', 'dragover'].forEach(function (ev) {
                    dropZone.addEventListener(
                        ev,
                        function (e) {
                            e.preventDefault();
                            e.stopPropagation();
                            setDropActive(true);
                        },
                        true
                    );
                });

                dropZone.addEventListener(
                    'dragleave',
                    function (e) {
                        e.preventDefault();
                        e.stopPropagation();
                        var rt = e.relatedTarget;
                        if (!rt || !dropZone.contains(rt)) setDropActive(false);
                    },
                    true
                );

                dropZone.addEventListener(
                    'drop',
                    function (e) {
                        e.preventDefault();
                        e.stopPropagation();
                        setDropActive(false);
                        var files = e.dataTransfer && e.dataTransfer.files;
                        if (!files || files.length === 0) return;
                        var dt = new DataTransfer();
                        dt.items.add(files[0]);
                        fileInput.files = dt.files;
                        fileInput.dispatchEvent(new Event('change', { bubbles: true }));
                    },
                    true
                );
            }

            uploadForm.addEventListener('submit', function (e) {
                if (uploadForm.getAttribute('data-uploading') === '1') {
                    e.preventDefault();
                    return;
                }
                uploadForm.setAttribute('data-uploading', '1');
                var btn = document.getElementById('rag-upload-submit');
                // Never disable the file input: successful controls must stay enabled or the file is omitted from multipart POST.
                if (btn) {
                    btn.disabled = true;
                    btn.setAttribute('aria-busy', 'true');
                    var label = btn.querySelector('.es-rag-upload-btn-label');
                    if (label) {
                        label.innerHTML =
                            '<span class="spinner-border spinner-border-sm me-2 align-middle" role="status" aria-hidden="true"></span>' +
                            '<span class="align-middle">Uploading…</span>';
                    }
                }
            });
        }

        var root = document.getElementById('rag-chat-root');
        if (!root) return;

        var conversationId = root.dataset.conversationId;
        var csrf = root.dataset.csrf;
        var messagesEl = document.getElementById('rag-messages');
        var form = document.getElementById('rag-form');
        var input = document.getElementById('rag-input');
        var errorEl = document.getElementById('rag-error');
        var sendBtn = document.getElementById('rag-send');

        if (!form || !messagesEl || !input) return;

        input.addEventListener('keydown', function (e) {
            if (e.key !== 'Enter' || e.shiftKey || e.isComposing) return;
            e.preventDefault();
            if (sendBtn.disabled || input.disabled) return;
            if (typeof form.requestSubmit === 'function') {
                form.requestSubmit();
            } else {
                form.dispatchEvent(new Event('submit', { cancelable: true, bubbles: true }));
            }
        });

        function showError(msg) {
            errorEl.textContent = msg;
            errorEl.classList.remove('d-none');
        }

        function hideError() {
            errorEl.classList.add('d-none');
            errorEl.textContent = '';
        }

        form.addEventListener('submit', function (e) {
            e.preventDefault();
            hideError();
            var text = input.value.trim();
            if (!text) return;

            appendUserBubble(messagesEl, text);
            input.value = '';
            sendBtn.disabled = true;
            input.disabled = true;
            sendBtn.classList.add('es-rag-send-loading');
            appendThinkingBubble(messagesEl);

            var body = new URLSearchParams();
            body.append('conversationId', conversationId);
            body.append('message', text);
            body.append('__RequestVerificationToken', csrf);

            fetch('/Rag/Send', {
                method: 'POST',
                credentials: 'same-origin',
                headers: {
                    'Content-Type': 'application/x-www-form-urlencoded',
                    'RequestVerificationToken': csrf
                },
                body: body
            })
                .then(function (res) {
                    return res.json().then(function (data) {
                        return { ok: res.ok, data: data };
                    });
                })
                .then(function (pack) {
                    removeThinkingBubble();
                    var data = pack.data;
                    if (!data || !data.ok) {
                        showError((data && data.error) || 'Request failed.');
                        return;
                    }
                    appendAssistantBubble(messagesEl, data.reply || '', data.similarityPercents);
                })
                .catch(function (err) {
                    removeThinkingBubble();
                    showError(err.message || 'Network error.');
                })
                .finally(function () {
                    sendBtn.disabled = false;
                    input.disabled = false;
                    sendBtn.classList.remove('es-rag-send-loading');
                    input.focus();
                });
        });

        input.focus();
    });
})();
