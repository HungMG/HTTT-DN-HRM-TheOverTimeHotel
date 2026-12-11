(function () {
    'use strict';
    document.addEventListener('DOMContentLoaded', () => {
        const dialog = document.querySelector('[data-event-details-dialog]');
        const assignment = document.querySelector('[data-event-assignment-dialog]');
        if (!dialog || !assignment) return;
        const detailsBody = dialog.querySelector('[data-event-details-body]');
        const assignmentBody = assignment.querySelector('[data-event-assignment-body]');
        const workspace = document.querySelector('[data-event-workspace]');
        const sidePane = document.querySelector('[data-event-side-pane]');
        const agendaView = document.querySelector('[data-event-agenda-view]');
        const subformHost = document.querySelector('[data-event-subform]');
        const subformBody = subformHost?.querySelector('[data-event-subform-body]');
        const subformBackdrop = document.querySelector('[data-subform-backdrop]');
        const modal = element => bootstrap.Modal.getOrCreateInstance(element);
        const ui = window.HotelEventUI;
        let originBody = subformBody || detailsBody;
        let trigger, memberTrigger, eventId, detailsRequest, assignmentRequest;
        let lastLoadedHref = null;
        let saving = false;

        function setActiveChip(activeId) {
            document.querySelectorAll('[data-event-link].is-subform-active').forEach(el => el.classList.remove('is-subform-active'));
            if (!activeId) return;
            document.querySelectorAll('[data-event-link][data-event-id="' + activeId + '"]').forEach(el => el.classList.add('is-subform-active'));
        }

        function showAgendaInPane() {
            if (!subformHost || saving) return;
            detailsRequest?.abort();
            subformHost.hidden = true;
            if (subformBackdrop) subformBackdrop.hidden = true;
            if (sidePane) sidePane.hidden = false;
            if (agendaView) agendaView.hidden = false;
            workspace?.classList.remove('is-subform-open');
            workspace?.classList.add('is-panel-open');
            setActiveChip(null);
            lastLoadedHref = null;
        }

        function closeSubform() {
            if (!subformHost || saving) return;
            detailsRequest?.abort();
            subformHost.hidden = true;
            if (subformBackdrop) subformBackdrop.hidden = true;
            if (agendaView) agendaView.hidden = false;
            if (sidePane) sidePane.hidden = true;
            workspace?.classList.remove('is-subform-open', 'is-panel-open');
            setActiveChip(null);
            lastLoadedHref = null;
        }
        window.HotelEventSubform = {
            close: closeSubform,
            showAgenda: showAgendaInPane,
            isOpen: () => Boolean(subformHost && !subformHost.hidden)
        };

        function message(body, text) {
            body.querySelector('[data-dialog-error]')?.remove();
            const alert = document.createElement('div');
            alert.className = 'alert alert-danger';
            alert.dataset.dialogError = '';
            alert.setAttribute('role', 'alert');
            alert.tabIndex = -1;
            alert.textContent = text;
            body.prepend(alert);
            alert.focus();
        }
        function selectSection(root, section, focus = false) {
            root.dataset.activeSection = section;
            root.querySelectorAll('[data-details-pane]').forEach(pane => pane.hidden = pane.dataset.detailsPane !== section);
            root.querySelectorAll('[data-details-section]').forEach(button => button.setAttribute('aria-pressed', String(button.dataset.detailsSection === section)));
            if (focus) {
                const pane = root.querySelector('[data-details-pane="' + section + '"]');
                pane.tabIndex = -1;
                // preventScroll: focus chỉ để phục vụ bàn phím/screen reader, không
                // cho trình duyệt cuộn modal-body lên đỉnh pane — hành vi cũ làm
                // thanh tab và header trượt ra khỏi màn hình sau mỗi lần chuyển tab.
                pane.focus({ preventScroll: true });
                // giữ thanh tab luôn trong tầm nhìn (an toàn cho trường hợp người
                // dùng đang cuộn sâu ở tab cũ)
                root.querySelector('.event-details-navigation')
                    ?.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
            }
        }
        function bindContent(body, notify = false) {
            ui.bindTimeForms(body);
            body.querySelectorAll('[data-assignment-role]').forEach(toggleCustomRole);
            body.querySelectorAll('[data-need-form]').forEach(updateNeedRoleSuggestions);
            const root = body.querySelector('[data-event-details]');
            if (!root) return;
            selectSection(root, root.dataset.activeSection);
            if (notify) document.dispatchEvent(new CustomEvent('hotel-event-updated', { detail: {
                id: root.dataset.eventId,
                name: root.dataset.eventName,
                time: root.dataset.eventTime,
                type: root.dataset.eventType,
                typeCode: root.dataset.eventTypeCode,
                count: root.dataset.eventCount,
                status: root.dataset.eventStatus, statusLabel: root.dataset.eventStatusLabel
            } }));
        }
        function updateNeedRoleSuggestions(form) {
            const department = form.elements.namedItem('Need.Department').value;
            const list = form.querySelector('[data-need-role-department="' + department + '"]');
            const input = form.elements.namedItem('Need.Role');
            if (list) input.setAttribute('list', list.id);
            else input.removeAttribute('list');
        }
        function toggleCustomRole(select) {
            const fields = select.closest('[data-assignment-person]').querySelector('[data-custom-role-fields]');
            const custom = fields.querySelector('[data-custom-role-name]');
            const enabled = select.selectedOptions[0]?.hasAttribute('data-custom-role') || false;
            fields.hidden = !enabled;
            custom.disabled = !enabled;
            custom.required = enabled;
        }
        async function readHtml(response) {
            const error = ui.responseError(response);
            if (error) throw new Error(error);
            const html = await response.text();
            const template = document.createElement('template');
            template.innerHTML = html;
            if (!template.content.querySelector('[data-event-details], [data-assignment-popup-form], [data-event-edit-subform]')) throw new Error('Không thể tải thông tin sự kiện. Vui lòng mở lại popup.');
            return template;
        }
        function replace(body, template, notify = false) {
            body.replaceChildren(template.content);
            bindContent(body, notify);
        }
        function focusMember() {
            if (memberTrigger?.isConnected) memberTrigger.focus();
            else originBody.querySelector('[data-details-section="staff"]')?.focus();
        }
        async function openDetails(link, forceModal = false) {
            if (saving) return;
            const reminderModalEl = document.querySelector('[data-month-end-reminder-dialog]');
            if (reminderModalEl) bootstrap.Modal.getInstance(reminderModalEl)?.hide();
            detailsRequest?.abort();
            const request = detailsRequest = new AbortController();
            const useSubform = Boolean(subformHost && subformBody) && !forceModal;
            const targetBody = useSubform ? subformBody : detailsBody;
            originBody = targetBody;
            trigger = link;
            eventId = link.dataset.eventId;
            lastLoadedHref = link.href;
            targetBody.textContent = 'Đang tải thông tin sự kiện…';
            targetBody.setAttribute('aria-busy', 'true');
            if (useSubform) {
                if (sidePane) sidePane.hidden = false;
                if (subformBackdrop) subformBackdrop.hidden = false;
                if (agendaView) agendaView.hidden = true;
                subformHost.hidden = false;
                workspace?.classList.remove('is-panel-open');
                workspace?.classList.add('is-subform-open');
                setActiveChip(eventId);
                subformBody.scrollTop = 0;
            } else {
                modal(dialog).show();
            }
            const url = new URL(link.href, window.location.origin);
            url.searchParams.set('popup', 'true');
            try {
                const template = await readHtml(await fetch(url, { credentials: 'same-origin', signal: request.signal }));
                if (!request.signal.aborted) replace(targetBody, template);
            } catch (error) {
                if (error.name !== 'AbortError') message(targetBody, error.message);
            } finally {
                if (!request.signal.aborted) targetBody.setAttribute('aria-busy', 'false');
            }
        }
        async function openEditSubform(link) {
            if (saving) return;
            detailsRequest?.abort();
            const request = detailsRequest = new AbortController();
            const targetBody = link.closest('[data-event-subform-body], [data-event-details-body]') || originBody;
            originBody = targetBody;
            targetBody.textContent = 'Đang tải biểu mẫu chỉnh sửa…';
            targetBody.setAttribute('aria-busy', 'true');
            const url = new URL(link.href, window.location.origin);
            url.searchParams.set('popup', 'true');
            try {
                const template = await readHtml(await fetch(url, { credentials: 'same-origin', signal: request.signal }));
                if (!request.signal.aborted) {
                    replace(targetBody, template);
                    targetBody.scrollTop = 0;
                    targetBody.querySelector('input[name="Input.Name"]')?.focus();
                }
            } catch (error) {
                if (error.name !== 'AbortError') message(targetBody, error.message);
            } finally {
                if (!request.signal.aborted) targetBody.setAttribute('aria-busy', 'false');
            }
        }
        async function reloadDetailsInOrigin() {
            if (saving || !lastLoadedHref) return;
            detailsRequest?.abort();
            const request = detailsRequest = new AbortController();
            const targetBody = originBody;
            targetBody.textContent = 'Đang tải thông tin sự kiện…';
            targetBody.setAttribute('aria-busy', 'true');
            const url = new URL(lastLoadedHref, window.location.origin);
            url.searchParams.set('popup', 'true');
            try {
                const template = await readHtml(await fetch(url, { credentials: 'same-origin', signal: request.signal }));
                if (!request.signal.aborted) {
                    replace(targetBody, template);
                    targetBody.scrollTop = 0;
                }
            } catch (error) {
                if (error.name !== 'AbortError') message(targetBody, error.message);
            } finally {
                if (!request.signal.aborted) targetBody.setAttribute('aria-busy', 'false');
            }
        }
        function openAssignment(button) {
            if (saving) return;
            const picker = button.closest('[data-member-picker]');
            const selected = [...picker.querySelectorAll('[data-choose-member]:checked')];
            if (!selected.length) return;
            const url = new URL(picker.dataset.assignmentUrl, window.location.origin);
            selected.forEach(employee => url.searchParams.append('employeeIds', employee.value));
            assignmentRequest?.abort();
            const request = assignmentRequest = new AbortController();
            assignment.querySelector('[data-event-assignment-title]').textContent = 'Phân công nhân viên';
            assignmentBody.textContent = 'Đang tải phân công…';
            assignmentBody.setAttribute('aria-busy', 'true');
            const show = async () => {
                try {
                    const template = await readHtml(await fetch(url, { credentials: 'same-origin', signal: request.signal }));
                    if (request.signal.aborted) return;
                    replace(assignmentBody, template);
                    assignmentBody.scrollTop = 0;
                    assignmentBody.querySelector('[data-assignment-role]')?.focus();
                } catch (error) {
                    if (error.name !== 'AbortError') message(assignmentBody, error.message);
                } finally {
                    if (!request.signal.aborted) assignmentBody.setAttribute('aria-busy', 'false');
                }
            };
            void show();
        }
        function openPicker(button) {
            if (saving) return;
            originBody = button.closest('[data-event-subform-body], [data-event-standalone]') || detailsBody;
            memberTrigger = button;
            const picker = button.closest('[data-department-card]').querySelector('[data-member-picker]').cloneNode(true);
            picker.hidden = false;
            picker.removeAttribute('id');
            const search = picker.querySelector('[data-member-search]');
            search.id = 'event-modal-member-search';
            picker.querySelector('label').htmlFor = search.id;
            assignment.querySelector('[data-event-assignment-title]').textContent = 'Chọn nhân viên';
            assignmentBody.replaceChildren(picker);
            assignment.showModal();
            search.focus();
        }
        document.addEventListener('click', event => {
            if (event.target.closest('[data-subform-back]')) {
                showAgendaInPane();
                return;
            }
            if (event.target.closest('[data-subform-close], [data-subform-backdrop]')) {
                closeSubform();
                return;
            }
            if (event.target.closest('[data-subform-expand]') && lastLoadedHref && !saving) {
                const syntheticLink = { href: lastLoadedHref, dataset: { eventId } };
                closeSubform();
                void openDetails(syntheticLink, true);
                return;
            }
            const editLink = event.target.closest('[data-event-edit-link]');
            if (editLink && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey && event.button === 0) {
                event.preventDefault();
                void openEditSubform(editLink);
                return;
            }
            if (event.target.closest('[data-event-edit-cancel]')) {
                event.preventDefault();
                void reloadDetailsInOrigin();
                return;
            }
            const link = event.target.closest('[data-event-link]');
            if (link && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey && event.button === 0) {
                event.preventDefault();
                void openDetails(link);
                return;
            }
            const riskToggle = event.target.closest('[data-risk-toggle]');
            if (riskToggle && !saving) {
                riskToggle.closest('[data-event-details]')?.querySelector('[data-risk-dialog]')?.showModal();
                return;
            }
            const riskClose = event.target.closest('[data-risk-close]');
            if (riskClose) { riskClose.closest('[data-risk-dialog]')?.close(); return; }
            const close = event.target.closest('[data-assignment-close]');
            if (close) { if (!saving) assignment.close(); return; }
            const next = event.target.closest('[data-continue-assignment]');
            if (next && !next.disabled) { openAssignment(next); return; }
            const root = event.target.closest('[data-event-details]');
            if (!root) return;
            const departmentFilter = event.target.closest('[data-staff-department-filter]');
            if (departmentFilter) {
                const directory = departmentFilter.closest('[data-event-staff]');
                const department = departmentFilter.dataset.staffDepartmentFilter;
                directory.querySelectorAll('[data-department-card]').forEach(card => {
                    card.hidden = department !== 'all' && card.dataset.departmentCard !== department;
                    // Lọc tới một phòng ban cụ thể thì tự bung card để thấy ngay danh sách
                    if (department !== 'all' && !card.hidden && 'open' in card) card.open = true;
                });
                directory.querySelectorAll('[data-staff-department-filter]').forEach(button => {
                    button.setAttribute('aria-pressed', String(button === departmentFilter));
                });
                return;
            }
            const confirmAcceptance = event.target.closest('[data-acceptance-confirm], [data-acceptance-cancel]');
            if (confirmAcceptance) {
                const confirmation = confirmAcceptance.closest('[data-acceptance-dialog]');
                const acceptanceForm = confirmation.closest('form');
                confirmation.close();
                if (confirmAcceptance.matches('[data-acceptance-confirm]')) {
                    acceptanceForm.dataset.acceptanceConfirmed = 'true';
                    acceptanceForm.requestSubmit();
                }
                return;
            }
            const cancelNeed = event.target.closest('[data-cancel-need]');
            if (cancelNeed) {
                const editor = root.querySelector('[data-need-editor]');
                if (editor) bootstrap.Collapse.getOrCreateInstance(editor, { toggle: false }).hide();
                root.querySelector('[data-new-need]')?.setAttribute('aria-expanded', 'false');
                return;
            }
            const editNeed = event.target.closest('[data-edit-need], [data-new-need]');
            if (editNeed) {
                const form = root.querySelector('[data-need-form]');
                if (!form) return;
                const data = editNeed.dataset;
                const field = name => form.elements.namedItem('Need.' + name);
                field('NeedId').value = data.editNeed || '0';
                field('Department').value = data.needDepartment || field('Department').options[0]?.value || '';
                field('Role').value = data.needRole || '';
                field('Count').value = data.needCount || '1';
                field('Reason').value = '';
                updateNeedRoleSuggestions(form);
                bootstrap.Collapse.getOrCreateInstance(root.querySelector('[data-need-editor]'), { toggle: false }).show();
                root.querySelector('[data-new-need]').setAttribute('aria-expanded', 'true');
                field('Reason').focus();
                return;
            }
            const section = event.target.closest('[data-details-section]');
            if (section) selectSection(root, section.dataset.detailsSection, true);
            const add = event.target.closest('[data-add-member]');
            if (add) openPicker(add);
        }, true);
        document.addEventListener('input', event => {
            if (!event.target.matches('[data-member-search]')) return;
            const picker = event.target.closest('[data-member-picker]');
            const normalize = value => value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').toLowerCase();
            const query = normalize(event.target.value.trim());
            const options = [...picker.querySelectorAll('[data-member-name]')];
            options.forEach(option => option.hidden = !normalize(option.dataset.memberName).includes(query));
            picker.querySelector('[data-member-empty]').hidden = options.some(option => !option.hidden);
        });
        document.addEventListener('keydown', event => {
            if (event.key === 'Escape' && event.target.closest('[data-acceptance-dialog][open], [data-risk-dialog][open]')) event.stopPropagation();
            else if (event.key === 'Escape' && subformHost && !subformHost.hidden && !saving && !document.querySelector('.modal.show, dialog[open]')) {
                closeSubform();
            }
        }, true);
        document.addEventListener('cancel', event => {
            if (event.target.matches('[data-risk-dialog]') && saving) event.preventDefault();
        });
        document.addEventListener('close', event => {
            if (event.target.matches('[data-risk-dialog]')) document.querySelector('[data-risk-toggle]')?.focus();
        });
        document.addEventListener('change', event => {
            if (event.target.matches('[name="Need.Department"]')) updateNeedRoleSuggestions(event.target.form);
            if (event.target.matches('[data-choose-member]')) {
                const picker = event.target.closest('[data-member-picker]');
                const count = picker.querySelectorAll('[data-choose-member]:checked').length;
                picker.querySelector('[data-selected-count]').textContent = '(' + count + ')';
                picker.querySelector('[data-continue-assignment]').disabled = count === 0;
            }
            if (event.target.matches('[data-assignment-role]')) {
                toggleCustomRole(event.target);
                const custom = event.target.closest('[data-assignment-person]').querySelector('[data-custom-role-name]');
                if (!custom.disabled) custom.focus();
            }
        });
        document.addEventListener('submit', async event => {
            const form = event.target;
            const isAssignment = form.matches('[data-assignment-popup-form]');
            const isEditSubform = form.matches('[data-event-edit-form]');
            if (!isAssignment && !isEditSubform && !form.closest('[data-event-details]')) return;
            event.preventDefault();
            if (saving) return;
            form.querySelectorAll('details').forEach(detail => detail.open = true);
            if (!form.reportValidity()) return;
            if (form.matches('[data-event-acceptance-form]')) {
                if (form.dataset.acceptanceConfirmed !== 'true') {
                    const confirmation = form.querySelector('[data-acceptance-dialog]');
                    confirmation.querySelector('[data-acceptance-period]').textContent = form.elements.namedItem('paymentPeriodId').selectedOptions[0].textContent;
                    confirmation.showModal();
                    confirmation.querySelector('[data-acceptance-cancel]').focus();
                    return;
                }
                delete form.dataset.acceptanceConfirmed;
            }
            saving = true;
            originBody = isAssignment ? originBody : form.closest('[data-event-subform-body], [data-event-standalone]') || detailsBody;
            const body = isAssignment ? assignmentBody : originBody;
            const scrollTop = form.matches('[data-preserve-scroll]') ? body.scrollTop : null;
            const buttons = [...body.querySelectorAll('button')].map(button => [button, button.disabled]);
            const data = new FormData(form, event.submitter);
            data.set('IsPopup', 'true');
            buttons.forEach(([button]) => button.disabled = true);
            body.setAttribute('aria-busy', 'true');
            try {
                const template = await readHtml(await fetch(form.action, { method: 'POST', body: data, credentials: 'same-origin' }));
                if (template.content.querySelector('[data-event-details]')) {
                    replace(originBody, template, true);
                    if (isAssignment) {
                        saving = false;
                        assignment.close();
                    } else {
                        const error = originBody.querySelector('.validation-summary-errors');
                        const status = error || originBody.querySelector('[role="alert"], [role="status"]');
                        if (status) { status.tabIndex = -1; status.focus({ preventScroll: scrollTop !== null && !error }); }
                        if (scrollTop !== null && !error) body.scrollTop = scrollTop;
                    }
                } else {
                    replace(body, template);
                    const error = body.querySelector('.validation-summary-errors');
                    if (error) { error.tabIndex = -1; error.focus(); }
                }
            } catch (error) {
                message(body, error.message);
            } finally {
                saving = false;
                body.setAttribute('aria-busy', 'false');
                buttons.forEach(([button, disabled]) => { if (button.isConnected) button.disabled = disabled; });
            }
        });
        dialog.addEventListener('hide.bs.modal', event => {
            if (saving) event.preventDefault();
            else detailsRequest?.abort();
        });
        dialog.addEventListener('hidden.bs.modal', () => {
            if (trigger?.isConnected) trigger.focus();
            else document.querySelector('[data-event-link][data-event-id="' + eventId + '"]')?.focus();
        });
        assignment.addEventListener('cancel', event => {
            if (saving) event.preventDefault();
        });
        assignment.addEventListener('close', () => {
            assignmentRequest?.abort();
            focusMember();
        });
        const standalone = document.querySelector('[data-event-standalone]');
        if (standalone) bindContent(standalone);
        const calendar = document.querySelector('[data-event-calendar]');
        if (calendar?.dataset.openEventId && calendar?.dataset.openEventUrl) {
            void openDetails({
                href: calendar.dataset.openEventUrl,
                dataset: { eventId: calendar.dataset.openEventId }
            });
        } else {
            const reminderModalEl = document.querySelector('[data-month-end-reminder-dialog]');
            if (reminderModalEl) {
                modal(reminderModalEl).show();
            }
        }
    });
})();
