(function () {
    'use strict';
    function moveDate(value, delta) {
        const date = new Date(value + 'T00:00:00Z');
        date.setUTCDate(date.getUTCDate() + delta);
        return date.toISOString().slice(0, 10);
    }
    function toggleDate(dates, date) {
        return dates.includes(date) ? dates.filter(value => value !== date) : [...dates, date].sort();
    }
    function selectionRange(dates, fallback) {
        const sorted = [...dates].sort();
        return { start: sorted[0] || fallback, end: sorted.at(-1) || fallback };
    }
    function canCreateSelection(dates, today) {
        return dates.length > 0 && dates.every(date => date >= today);
    }
    function selectedOccurrences(cards, dates) {
        return [...dates].sort().flatMap(day => cards.filter(item => item.days.includes(day)).map(item => ({ ...item, day })));
    }
    function calendarUrl(base, year, month, date, dates) {
        const query = new URLSearchParams({ year, month, date });
        if (dates) query.set('dates', dates.join(','));
        return base + '?' + query;
    }
    function createUrl(base, year, month, date, endDate = date) {
        const query = new URLSearchParams({ date, returnYear: year, returnMonth: month, returnDate: date });
        if (endDate !== date) query.set('endDate', endDate);
        return base + '?' + query;
    }
    function validTimeRange(start, end) {
        return !start || !end || new Date(start + '+07:00') < new Date(end + '+07:00');
    }
    function responseError(response) {
        const path = response.url ? new URL(response.url).pathname.toLowerCase() : '';
        if (response.status === 403 || path.endsWith('/account/accessdenied')) return 'Bạn không có quyền thực hiện thao tác sự kiện này.';
        if (response.status === 401 || path.endsWith('/account/login')) return 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại rồi thử lại.';
        if (response.status === 400) return 'Phiên biểu mẫu đã thay đổi. Hãy đóng rồi mở lại popup để thử lại.';
        if (response.status === 422) return 'Sự kiện phải được tạo trước 17:00 Thứ Bảy của tuần liền trước tuần diễn ra (giờ Việt Nam). Vui lòng tải lại trang và chọn ngày khác.';
        if (!response.ok) return 'Máy chủ gặp lỗi khi xử lý sự kiện. Vui lòng thử lại hoặc báo quản trị viên.';
        if (response.redirected) return 'Phản hồi từ máy chủ không hợp lệ. Vui lòng tải lại trang rồi thử lại.';
        return null;
    }
    function handleDayInteraction(event, select, create) {
        const cell = event.target.closest('[data-calendar-day]');
        if (!cell || event.target.closest('a, button, input, select, textarea')) return;
        if (event.type === 'dblclick') create(cell.dataset.date);
        else if (event.type === 'click' && !(event.detail > 1)) select(cell.dataset.date, false, true, { multi: event.ctrlKey || event.metaKey, range: event.shiftKey });
        else if (event.type === 'keydown' && (event.key === 'Enter' || event.key === ' ')) {
            event.preventDefault();
            select(cell.dataset.date, false, true, { multi: event.ctrlKey || event.metaKey, range: event.shiftKey });
        }
        else if (event.type === 'keydown' && ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(event.key)) {
            event.preventDefault();
            const delta = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 }[event.key];
            select(moveDate(cell.dataset.date, delta), true, false);
        }
    }
    function bindTimeForms(root) {
        root.querySelectorAll('[data-event-time-form]').forEach(form => {
            if (form.dataset.timeBound) return;
            form.dataset.timeBound = 'true';
            const start = form.querySelector('[data-event-start]');
            const end = form.querySelector('[data-event-end]');
            function validate() {
                end.setCustomValidity(validTimeRange(start.value, end.value) ? '' : 'Thời gian kết thúc phải sau thời gian bắt đầu.');
            }
            start.addEventListener('input', validate);
            end.addEventListener('input', validate);
            form.addEventListener('submit', event => {
                validate();
                if (!end.checkValidity()) {
                    event.preventDefault();
                    end.reportValidity();
                }
            });
            validate();
        });
    }
    function bindDepartmentEmployeeFiltering(root) {
        root.querySelectorAll('[data-staff-assignment-form]').forEach(form => {
            if (form.dataset.deptFilterBound) return;
            form.dataset.deptFilterBound = 'true';
            const deptSelect = form.querySelector('[data-department-select]');
            const empSelect = form.querySelector('[data-employee-select]');
            if (!deptSelect || !empSelect) return;

            const allOptions = Array.from(empSelect.querySelectorAll('option')).map(opt => ({
                value: opt.value,
                text: opt.textContent,
                department: opt.dataset.department || '',
                selected: opt.selected
            }));

            function filterEmployees(preserveSelected) {
                const selectedDept = deptSelect.value;
                const currentSelectedValue = preserveSelected ? empSelect.value : '';

                empSelect.innerHTML = '';
                const defaultOpt = document.createElement('option');
                defaultOpt.value = '';
                defaultOpt.textContent = selectedDept ? '-- Chọn nhân viên --' : '-- Vui lòng chọn phòng ban trước --';
                empSelect.appendChild(defaultOpt);

                allOptions.forEach(opt => {
                    if (!opt.value) return;
                    if (!selectedDept || opt.department === selectedDept) {
                        const el = document.createElement('option');
                        el.value = opt.value;
                        el.textContent = opt.text;
                        el.dataset.department = opt.department;
                        if (opt.value === currentSelectedValue) {
                            el.selected = true;
                        }
                        empSelect.appendChild(el);
                    }
                });

                empSelect.disabled = !selectedDept;
                if (!preserveSelected) {
                    empSelect.value = '';
                }
            }

            deptSelect.addEventListener('change', () => {
                filterEmployees(false);
            });

            filterEmployees(true);
        });
    }
    function showToast(message, type = 'success') {
        let stack = document.querySelector('.hotel-toast-stack');
        if (!stack) {
            stack = document.createElement('div');
            stack.className = 'hotel-toast-stack';
            stack.setAttribute('aria-live', 'polite');
            document.body.appendChild(stack);
        }
        const toast = document.createElement('div');
        toast.className = `hotel-toast hotel-toast--${type}`;
        toast.setAttribute('role', type === 'success' ? 'status' : 'alert');

        const icon = document.createElement('i');
        icon.className = `bi ${type === 'success' ? 'bi-check-circle-fill' : type === 'warning' ? 'bi-exclamation-triangle-fill' : 'bi-x-circle-fill'}`;

        const body = document.createElement('div');
        body.className = 'hotel-toast-body';
        body.textContent = message;

        const close = document.createElement('button');
        close.type = 'button';
        close.className = 'hotel-toast-close';
        close.innerHTML = '<i class="bi bi-x-lg"></i>';
        close.setAttribute('aria-label', 'Đóng thông báo');

        function dismiss() {
            toast.classList.add('is-leaving');
            window.setTimeout(() => toast.remove(), 240);
        }

        close.addEventListener('click', dismiss);
        toast.append(icon, body, close);
        stack.appendChild(toast);
        window.setTimeout(dismiss, 4500);
    }
    function showConfirm({ title, message, confirmText = 'Xác nhận', cancelText = 'Hủy bỏ', danger = false }) {
        return new Promise(resolve => {
            const backdrop = document.createElement('div');
            backdrop.className = 'hotel-confirm-backdrop';
            backdrop.innerHTML = `
                <div class="hotel-confirm-card" role="dialog" aria-modal="true">
                    <div class="hotel-confirm-card__icon ${danger ? 'hotel-confirm-card__icon--danger' : 'hotel-confirm-card__icon--primary'}">
                        <i class="bi ${danger ? 'bi-exclamation-triangle' : 'bi-arrow-repeat'}"></i>
                    </div>
                    <h5 class="fw-bold text-navy mb-2">${title}</h5>
                    <p class="text-muted small mb-4">${message}</p>
                    <div class="d-flex justify-content-end gap-2">
                        <button type="button" class="event-secondary-button event-secondary-button--sm" data-modal-cancel>${cancelText}</button>
                        <button type="button" class="${danger ? 'event-action-btn event-action-btn--danger' : 'event-primary-button event-primary-button--sm'}" data-modal-confirm>${confirmText}</button>
                    </div>
                </div>
            `;
            function cleanup(result) {
                backdrop.remove();
                resolve(result);
            }
            backdrop.querySelector('[data-modal-confirm]').addEventListener('click', () => cleanup(true));
            backdrop.querySelector('[data-modal-cancel]').addEventListener('click', () => cleanup(false));
            backdrop.addEventListener('click', e => { if (e.target === backdrop) cleanup(false); });
            document.body.appendChild(backdrop);
            backdrop.querySelector('[data-modal-confirm]').focus();
        });
    }
    if (typeof module !== 'undefined' && module.exports) module.exports = { moveDate, calendarUrl, createUrl, handleDayInteraction, validTimeRange, toggleDate, selectionRange, responseError, canCreateSelection, selectedOccurrences, bindDepartmentEmployeeFiltering, showToast, showConfirm };
    if (typeof document === 'undefined') return;
    window.HotelEventUI = { responseError, bindTimeForms, showToast, showConfirm };
    document.addEventListener('DOMContentLoaded', function () {
        bindTimeForms(document);
        bindDepartmentEmployeeFiltering(document);
        const calendar = document.querySelector('[data-event-calendar]');
        if (!calendar) return;
        const workspace = document.querySelector('[data-event-workspace]');
        const sidePane = document.querySelector('[data-event-side-pane]');
        const agendaView = document.querySelector('[data-event-agenda-view]');
        const subbarHint = document.querySelector('[data-subbar-hint]');
        const year = Number(calendar.dataset.year), month = Number(calendar.dataset.month);
        const createButtons = document.querySelectorAll('[data-create-event]');
        const agendaCreateButton = document.querySelector('[data-agenda-create-event]');
        const agendaClearButton = document.querySelector('[data-agenda-clear]');
        const selectedTitle = document.querySelector('[data-selected-title]');
        const selectedHoliday = document.querySelector('[data-selected-holiday]');
        const selectedCount = document.querySelector('[data-selected-count]');
        const selectedList = document.querySelector('[data-selected-events]');
        const createNote = document.querySelector('[data-create-date-note]');
        const cards = JSON.parse(document.getElementById('event-calendar-data').textContent);
        const dayMetaEl = document.getElementById('event-calendar-day-meta');
        const dayMetaMap = dayMetaEl ? JSON.parse(dayMetaEl.textContent) : {};
        const typeFilter = document.querySelector('[data-event-type-filter]');
        const statusFilter = document.querySelector('[data-event-status-filter]');
        const cardsById = new Map(cards.map(item => [String(item.id), item]));
        const matchesFilter = item => item && (!typeFilter.value || item.typeCode === typeFilter.value)
            && (!statusFilter.value || item.status === statusFilter.value);
        const calendarCount = document.querySelector('[data-calendar-count]');
        const datesQuery = new URLSearchParams(window.location.search).get('dates');
        let selectedDates = datesQuery === null ? [] : [...new Set(datesQuery.split(','))].filter(date =>
            /^\d{4}-\d{2}-\d{2}$/.test(date) && calendar.querySelector('[data-date="' + date + '"]'));
        const dialog = document.querySelector('[data-event-create-dialog]');
        const dialogBody = dialog?.querySelector('[data-event-create-body]');
        let popupRequest;
        let popupSaving = false;
        let popupTrigger;
        function renderSelection(date, focus = false) {
            const selectedCell = calendar.querySelector('[data-date="' + date + '"]');
            if (!selectedCell) {
                const [nextYear, nextMonth] = date.split('-').map(Number);
                if (focus && nextYear >= 1900 && nextYear <= 2100) window.location.assign(calendarUrl(calendar.dataset.indexUrl, nextYear, nextMonth, date));
                return;
            }
            calendar.querySelectorAll('[data-calendar-day]').forEach(cell => {
                const active = selectedDates.includes(cell.dataset.date);
                cell.classList.toggle('is-selected', active);
                cell.setAttribute('aria-selected', String(active));
                cell.tabIndex = cell === selectedCell ? 0 : -1;
            });
            const formatDay = value => value.split('-').reverse().join('/');
            selectedTitle.textContent = selectedDates.length === 1 ? formatDay(selectedDates[0]) : selectedDates.length + ' ngày đã chọn';
            if (selectedHoliday) {
                selectedHoliday.replaceChildren();
                const focusDate = selectedDates.length === 1 ? selectedDates[0] : date;
                const meta = dayMetaMap[focusDate];
                if (meta) {
                    if (meta.lunarFull) {
                        const lunarLine = document.createElement('div');
                        lunarLine.className = 'small text-muted';
                        lunarLine.innerHTML = '<i class="bi bi-moon-stars me-1" aria-hidden="true"></i>Âm lịch VN: <strong></strong>';
                        lunarLine.querySelector('strong').textContent = meta.lunarFull;
                        selectedHoliday.append(lunarLine);
                    }
                    if (meta.holidayName) {
                        const banner = document.createElement('div');
                        banner.className = meta.isComp ? 'agenda-holiday-banner agenda-holiday-banner-comp' : 'agenda-holiday-banner agenda-holiday-banner-official';
                        const titleEl = document.createElement('div');
                        titleEl.className = 'fw-bold';
                        titleEl.textContent = (meta.isComp ? '🗓 ' : '🏮 ') + meta.holidayName;
                        const scopeEl = document.createElement('div');
                        scopeEl.className = 'mt-1';
                        scopeEl.textContent = meta.isAdminOnly
                            ? 'Chỉ áp dụng khối Ca Hành chính (khối đi ca 24/7 làm bình thường).'
                            : 'Áp dụng toàn khách sạn (300% khi đi làm).';
                        banner.append(titleEl, scopeEl);
                        selectedHoliday.append(banner);
                    }
                }
            }
            const events = selectedOccurrences(cards.filter(matchesFilter), selectedDates);
            selectedCount.textContent = selectedDates.map(formatDay).join(', ') + (selectedDates.length ? ' · ' : '') + events.length + ' sự kiện';
            selectedList.replaceChildren();
            if (!events.length) {
                const empty = document.createElement('p');
                empty.className = 'event-empty';
                empty.textContent = selectedDates.length ? 'Chưa có sự kiện trong các ngày đã chọn.' : 'Nhấp vào ô ngày để chọn. Có thể chọn nhiều ngày.';
                selectedList.append(empty);
            }
            events.forEach(item => {
                const link = document.createElement('a');
                link.className = 'event-agenda-card';
                link.dataset.eventLink = '';
                link.dataset.eventId = item.id;
                link.href = item.url + '&returnDate=' + encodeURIComponent(item.day);
                const time = document.createElement('span');
                time.className = 'event-eyebrow';
                time.textContent = formatDay(item.day) + ' · ' + item.time + ' · ' + item.type;
                const name = document.createElement('strong');
                name.textContent = item.name;
                const meta = document.createElement('span');
                meta.textContent = item.venue + ' · ' + item.count + ' nhân sự';
                const status = document.createElement('span');
                status.className = 'event-status event-status-' + item.status;
                status.textContent = item.statusLabel;
                link.append(time, name, meta, status);
                selectedList.append(link);
            });
            const earliest = calendar.dataset.earliestEventDate;
            const hasValidSelection = canCreateSelection(selectedDates, earliest);
            const range = hasValidSelection
                ? selectionRange(selectedDates, earliest)
                : { start: earliest, end: earliest };
            createButtons.forEach(button => {
                button.setAttribute('aria-disabled', 'false');
                button.tabIndex = 0;
                button.href = createUrl(calendar.dataset.createUrl, year, month, range.start, range.end);
            });
            if (agendaCreateButton) {
                agendaCreateButton.hidden = !hasValidSelection;
                if (hasValidSelection) {
                    agendaCreateButton.href = createUrl(calendar.dataset.createUrl, year, month, range.start, range.end);
                    agendaCreateButton.innerHTML = selectedDates.length > 1
                        ? '<i class="bi bi-plus-lg" aria-hidden="true"></i> Tạo sự kiện (' + formatDay(range.start) + ' → ' + formatDay(range.end) + ')'
                        : '<i class="bi bi-plus-lg" aria-hidden="true"></i> Tạo sự kiện ngày ' + formatDay(range.start);
                }
            }
            if (agendaClearButton) {
                agendaClearButton.hidden = selectedDates.length === 0;
            }
            if (createNote) {
                createNote.hidden = hasValidSelection || selectedDates.length === 0;
                createNote.textContent = 'Ngày đã chọn trước mốc ' + formatDay(earliest) + ' nên chỉ xem sự kiện. Bấm "Tạo sự kiện" trên thanh công cụ để tạo từ ' + formatDay(earliest) + '.';
            }
            calendar.querySelectorAll('[data-event-link]').forEach(link => {
                const url = new URL(link.href, window.location.origin);
                url.searchParams.set('returnDate', date);
                link.href = url.pathname + url.search;
            });
            history.replaceState(null, '', calendarUrl(calendar.dataset.indexUrl, year, month, date, selectedDates));
            if (focus) selectedCell.focus();
        }
        function openAgendaPane() {
            if (!sidePane) return;
            sidePane.hidden = false;
            if (agendaView) agendaView.hidden = false;
            workspace?.classList.remove('is-subform-open');
            workspace?.classList.add('is-panel-open');
        }
        function closeSidePane(clearSelection = false) {
            if (!sidePane) return;
            sidePane.hidden = true;
            workspace?.classList.remove('is-panel-open', 'is-subform-open');
            if (clearSelection && selectedDates.length > 0) {
                selectedDates = [];
                renderSelection(calendar.dataset.selected);
                if (subbarHint) {
                    subbarHint.textContent = 'Nhấp chọn ngày · giữ Ctrl hoặc Shift để chọn nhiều ngày · nhấp đúp ngày hợp lệ để tạo nhanh';
                }
            }
        }
        document.addEventListener('click', event => {
            if (event.target.closest('[data-agenda-close], [data-agenda-clear]')) {
                closeSidePane(true);
            }
        });
        function applyFilters() {
            calendarCount.textContent = cards.filter(matchesFilter).length + ' sự kiện · giờ Việt Nam';
            calendar.querySelectorAll('[data-calendar-day]').forEach(cell => {
                let count = 0;
                cell.querySelectorAll('[data-event-link]').forEach(link => {
                    const matches = matchesFilter(cardsById.get(link.dataset.eventId));
                    link.hidden = !matches || count >= 3;
                    if (matches) count++;
                });
                const more = cell.querySelector('[data-event-day-more]');
                more.hidden = count <= 3;
                more.textContent = '+' + (count - 3) + ' sự kiện';
                cell.setAttribute('aria-label', cell.getAttribute('aria-label').replace(/\d+ sự kiện/, count + ' sự kiện'));
            });
            const selected = new URLSearchParams(window.location.search).get('date') || calendar.dataset.selected;
            renderSelection(selected);
        }
        typeFilter.addEventListener('change', applyFilters);
        statusFilter.addEventListener('change', applyFilters);
        function buildDateRange(fromDate, toDate) {
            const [start, end] = fromDate <= toDate ? [fromDate, toDate] : [toDate, fromDate];
            const out = [];
            for (let cur = start; cur <= end && out.length < 42; cur = moveDate(cur, 1)) {
                if (calendar.querySelector('[data-date="' + cur + '"]')) out.push(cur);
            }
            return out;
        }
        function select(date, focus = false, toggle = true, modifiers = {}) {
            if (window.HotelEventSubform?.isOpen()) {
                window.HotelEventSubform.showAgenda();
            }
            if (toggle) {
                if (modifiers.range && selectedDates.length > 0) {
                    const anchor = selectedDates[0];
                    selectedDates = buildDateRange(anchor, date);
                } else if (modifiers.multi) {
                    selectedDates = toggleDate(selectedDates, date);
                } else {
                    selectedDates = (selectedDates.length === 1 && selectedDates[0] === date) ? [] : [date];
                }
            }
            renderSelection(date, focus);
            if (selectedDates.length > 0) {
                openAgendaPane();
            } else {
                closeSidePane(false);
            }
            if (subbarHint) {
                if (!selectedDates.length) {
                    subbarHint.textContent = 'Nhấp chọn ngày · giữ Ctrl hoặc Shift để chọn nhiều ngày · nhấp đúp ngày hợp lệ để tạo nhanh';
                } else {
                    const focusMeta = dayMetaMap[date];
                    const dLabel = selectedDates.length === 1
                        ? date.split('-').reverse().join('/') + (focusMeta?.lunarFull ? ' · ' + focusMeta.lunarFull : '')
                        : selectedDates.length + ' ngày (' + selectedDates[0].split('-').reverse().join('/') + ' → ' + selectedDates.at(-1).split('-').reverse().join('/') + ')';
                    subbarHint.textContent = 'Đang chọn: ' + dLabel;
                }
            }
        }
        async function openPopup() {
            if (!dialog || dialog.classList.contains('show')) return;
            const earliest = calendar.dataset.earliestEventDate;
            const range = canCreateSelection(selectedDates, earliest)
                ? selectionRange(selectedDates, earliest)
                : { start: earliest, end: earliest };
            popupRequest?.abort();
            const request = popupRequest = new AbortController();
            const url = new URL(createUrl(calendar.dataset.createUrl, year, month, range.start, range.end), window.location.origin);
            url.searchParams.set('popup', 'true');
            dialogBody.textContent = 'Đang tải biểu mẫu…';
            dialogBody.setAttribute('aria-busy', 'true');
            popupTrigger = document.activeElement;
            bootstrap.Modal.getOrCreateInstance(dialog).show();
            try {
                const response = await fetch(url, { signal: request.signal, credentials: 'same-origin' });
                const error = responseError(response);
                if (error) throw new Error(error);
                const html = await response.text();
                if (request.signal.aborted) return;
                dialogBody.innerHTML = html;
                bindTimeForms(dialogBody);
            } catch (error) {
                if (error.name !== 'AbortError') dialogBody.textContent = error.message;
            } finally {
                if (!request.signal.aborted) dialogBody.setAttribute('aria-busy', 'false');
            }
        }
        function create(date) {
            if (!createButtons.length || date < calendar.dataset.earliestEventDate) return;
            selectedDates = [date];
            renderSelection(date);
            void openPopup();
        }
        ['click', 'dblclick', 'keydown'].forEach(type => calendar.addEventListener(type, event => handleDayInteraction(event, select, create)));
        createButtons.forEach(button => button.addEventListener('click', event => {
            event.preventDefault();
            void openPopup();
        }));
        agendaCreateButton?.addEventListener('click', event => {
            event.preventDefault();
            void openPopup();
        });
        dialog?.addEventListener('hide.bs.modal', event => {
            if (popupSaving) event.preventDefault();
            else popupRequest?.abort();
        });
        dialog?.addEventListener('hidden.bs.modal', () => {
            if (popupTrigger?.isConnected) popupTrigger.focus();
            else calendar.querySelector('[tabindex="0"]')?.focus();
        });
        dialog?.addEventListener('submit', async event => {
            const form = event.target.closest('[data-event-popup-form]');
            if (!form) return;
            event.preventDefault();
            if (popupSaving || !form.reportValidity()) return;
            popupSaving = true;
            const buttons = dialog.querySelectorAll('button');
            buttons.forEach(button => button.disabled = true);
            dialogBody.querySelector('[data-popup-error]')?.remove();
            try {
                const response = await fetch(form.action, { method: 'POST', body: new FormData(form), credentials: 'same-origin' });
                const error = responseError(response);
                if (error) throw new Error(error);
                if (response.headers.get('content-type')?.includes('application/json')) {
                    const result = await response.json();
                    const url = new URL(result.redirectUrl, window.location.origin);
                    if (url.origin !== window.location.origin) throw new Error('Địa chỉ trả về không hợp lệ.');
                    if (Number(url.searchParams.get('year')) === year && Number(url.searchParams.get('month')) === month) url.searchParams.set('dates', selectedDates.join(','));
                    window.location.assign(url.toString());
                } else {
                    dialogBody.innerHTML = await response.text();
                    bindTimeForms(dialogBody);
                    dialogBody.querySelector('.event-validation')?.scrollIntoView({ block: 'nearest' });
                }
            } catch (error) {
                const message = document.createElement('div');
                message.className = 'alert alert-danger';
                message.dataset.popupError = '';
                message.setAttribute('role', 'alert');
                message.textContent = error.message;
                dialogBody.prepend(message);
            } finally {
                popupSaving = false;
                buttons.forEach(button => button.disabled = false);
            }
        });
        renderSelection(calendar.dataset.selected);
        const monthDropdown = document.querySelector('[data-month-dropdown]');
        if (monthDropdown) {
            document.addEventListener('click', event => {
                if (monthDropdown.open && !monthDropdown.contains(event.target)) {
                    monthDropdown.removeAttribute('open');
                }
            });
            document.addEventListener('keydown', event => {
                if (event.key === 'Escape' && monthDropdown.open) {
                    monthDropdown.removeAttribute('open');
                    monthDropdown.querySelector('summary')?.focus();
                }
            });
        }
        document.addEventListener('hotel-event-updated', event => {
            const update = event.detail;
            const item = cards.find(card => card.id === Number(update.id));
            if (!item) return;
            Object.assign(item, { status: update.status, statusLabel: update.statusLabel });
            if (update.name) item.name = update.name;
            if (update.time) item.time = update.time;
            if (update.type) item.type = update.type;
            if (update.typeCode) item.typeCode = update.typeCode;
            if (update.count !== '' && update.count != null) item.count = Number(update.count);
            calendar.querySelectorAll('[data-event-link]').forEach(link => {
                if (Number(link.dataset.eventId) !== item.id) return;
                const wasActive = link.classList.contains('is-subform-active');
                link.className = 'event-calendar-chip event-chip-' + item.status + (wasActive ? ' is-subform-active' : '');
                link.dataset.eventType = item.typeCode;
                link.title = item.name + ' · ' + item.statusLabel;
                const timeEl = link.querySelector('.event-chip-time');
                if (timeEl) timeEl.textContent = item.time;
                const nameEl = link.querySelector('strong');
                if (nameEl) nameEl.textContent = item.name;
                const statusEl = link.querySelector('.event-chip-status');
                if (statusEl) statusEl.textContent = item.statusLabel;
                const meta = link.querySelector('.event-chip-meta');
                if (meta) meta.textContent = item.statusLabel + ' · ' + item.count + ' người';
            });
            applyFilters();
        });
    });
})();
