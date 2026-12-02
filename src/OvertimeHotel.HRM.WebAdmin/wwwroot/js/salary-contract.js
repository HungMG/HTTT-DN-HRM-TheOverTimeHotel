(function () {
    'use strict';
    const requests = new WeakMap();
    const lastQuotes = new WeakMap();
    const money = new Intl.NumberFormat('vi-VN');
    const field = (form, contract, amendment) => form.elements[contract] || form.elements[amendment];

    function initPromotionForm(body, close, onSuccess) {
        const denied = body.querySelector('[data-promotion-denied]');
        if (denied) {
            denied.querySelector('[data-promotion-denied-back]').addEventListener('click', close);
            return;
        }
        const form = body.querySelector('[data-promotion-form]');
        if (!form) return;
        const employee = form.querySelector('[data-promotion-employee]');
        const contract = form.querySelector('[data-promotion-contract]');
        const filterContracts = () => {
            for (const option of contract.options) {
                if (!option.value) continue;
                option.hidden = option.disabled = option.dataset.employeeId !== employee.value;
            }
            if (contract.selectedOptions[0]?.disabled) contract.value = '';
        };
        employee.addEventListener('change', filterContracts);
        filterContracts();
        form.querySelector('[data-promotion-cancel]').addEventListener('click', close);
        form.addEventListener('submit', async event => {
            event.preventDefault();
            const button = form.querySelector('[type="submit"]');
            button.disabled = true;
            try {
                const response = await fetch(form.action, { method: 'POST', body: new FormData(form) });
                if (!response.ok) throw new Error('Không thể gửi đề xuất. Vui lòng thử lại.');
                if ((response.headers.get('content-type') || '').includes('application/json')) {
                    const result = await response.json();
                    if (!result.success) throw new Error(result.message || 'Không thể gửi đề xuất.');
                    onSuccess(result.message);
                } else {
                    body.innerHTML = await response.text();
                    initPromotionForm(body, close, onSuccess);
                }
            } catch (error) {
                const alert = document.createElement('div');
                alert.className = 'alert alert-danger';
                alert.setAttribute('role', 'alert');
                alert.textContent = error.message || 'Không thể gửi đề xuất.';
                form.prepend(alert);
                button.disabled = false;
            }
        });
    }

    function openPromotionPopup(url, region) {
        const modalEl = document.getElementById('amendmentPromotionModal');
        const detailsEl = document.getElementById('contractDetailsModal');
        if (!modalEl || !detailsEl) return;
        const body = modalEl.querySelector('[data-promotion-content]');
        const modal = bootstrap.Modal.getOrCreateInstance(modalEl);
        const details = bootstrap.Modal.getOrCreateInstance(detailsEl);
        body.textContent = 'Đang tải biểu mẫu...';
        detailsEl.addEventListener('hidden.bs.modal', () => modal.show(), { once: true });
        modalEl.addEventListener('hidden.bs.modal', () => details.show(), { once: true });
        details.hide();
        fetch(url).then(response => {
            if (!response.ok) throw new Error('Không thể tải biểu mẫu đề xuất thăng chức.');
            return response.text();
        }).then(html => {
            body.innerHTML = html;
            initPromotionForm(body, () => modal.hide(), message => {
                const notice = document.createElement('div');
                notice.className = 'alert alert-success';
                notice.setAttribute('role', 'status');
                notice.textContent = message;
                region.querySelector('[data-amendment-promotion]')?.remove();
                region.prepend(notice);
                modal.hide();
            });
        }).catch(error => { body.textContent = error.message; });
    }

    function formatCommas(val) {
        if (val === null || val === undefined || val === '') return '';
        const digits = String(val).replace(/\D/g, '');
        if (!digits) return '';
        return digits.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    }

    function validateSalaryInput(salary) {
        if (!salary) return;
        const raw = salary.value.replace(/\D/g, '');
        if (!raw) {
            salary.setCustomValidity(salary.required ? 'Vui lòng nhập mức lương.' : '');
            return;
        }
        const val = Number(raw);
        const min = Number(salary.min);
        const max = Number(salary.max);
        if (!Number.isNaN(min) && min > 0 && val < min) {
            salary.setCustomValidity('Mức lương tối thiểu là ' + money.format(min) + ' VNĐ/tháng.');
        } else if (!Number.isNaN(max) && max > 0 && val > max) {
            salary.setCustomValidity(
                salary.dataset.customCapActive === 'true'
                    ? 'Mức lương ngoài khung không được vượt quá lương Tổng Giám Đốc (' + money.format(max) + ' VNĐ/tháng).'
                    : 'Mức lương tối đa là ' + money.format(max) + ' VNĐ/tháng.'
            );
        } else {
            salary.setCustomValidity('');
        }
    }

    function applyBandLimits(form, data) {
        const hint = form?.querySelector('[data-salary-band]');
        const salary = field(form, 'Contract.LuongCoBan', 'salary');
        if (!hint || !salary || !data) return;

        const amendment = form.matches('[data-salary-amendment-form]');
        const probation = !amendment && form.elements['Contract.HinhThucHopDong']?.value === 'THU_VIEC';
        const wrapper = form.querySelector('[data-custom-salary-wrapper]');
        const toggle = form.querySelector('[data-custom-salary-toggle]');
        const eligible = !probation && Boolean(data.allowCustomSalary);

        if (wrapper) wrapper.hidden = !eligible;
        if (toggle) {
            toggle.disabled = !eligible;
            if (!eligible) toggle.checked = false;
        }

        const useCustom = eligible && Boolean(toggle?.checked);
        const gmCap = Number(data.gmSalaryCap);
        const customMax = (!Number.isNaN(gmCap) && gmCap > 0) ? Math.max(data.minimum, gmCap) : data.maximum;
        const effectiveMax = useCustom ? customMax : data.maximum;

        salary.min = String(probation ? data.probationSalary : data.minimum);
        salary.max = String(probation ? data.probationSalary : effectiveMax);
        salary.dataset.customCapActive = useCustom ? 'true' : 'false';
        if (probation) salary.value = formatCommas(data.probationSalary);
        validateSalaryInput(salary);

        const capSourceLabel = data.gmCapFromSittingDirector
            ? 'theo lương Tổng Giám Đốc hiện tại'
            : 'mức tối đa khung Tổng Giám Đốc';

        if (amendment) {
            const tierName = data.tenureTier || (data.tenureMonths < 12 ? 'Dưới 1 năm' : data.tenureMonths < 36 ? 'Từ 1 đến dưới 3 năm' : 'Từ 3 năm trở lên');
            const tenureText = data.tenureLabel || (data.tenureMonths + ' tháng');
            const rangeLabel = useCustom
                ? `<strong>Ngoài khung cho phép:</strong> <span class="text-primary fw-bold">${money.format(data.minimum)} – ${money.format(effectiveMax)} VNĐ/tháng</span> <span class="text-muted">(${capSourceLabel})</span>`
                : `<strong>Khung áp dụng:</strong> <span class="text-success fw-bold">${money.format(data.minimum)} – ${money.format(data.maximum)} VNĐ/tháng</span>`;
            let infoHtml = `<div class="p-2 mt-2 bg-light rounded border border-secondary-subtle">
                <div class="fw-semibold text-primary"><i class="bi bi-stars me-1"></i>Đề xuất khung lương theo thâm niên:</div>
                <div class="text-dark small mt-1">• ${rangeLabel}</div>
                <div class="text-muted small">
                    • <strong>Thâm niên:</strong> ${tenureText} (Bậc: <strong>${tierName}</strong>)
                </div>`;
            const currentSalaryText = data.currentSalary == null
                ? 'Chưa xác định' : money.format(data.currentSalary) + ' VNĐ/tháng';
            infoHtml += `<div class="text-muted small">
                • <strong>Mức lương hiện tại:</strong> ${currentSalaryText}
            </div>`;
            infoHtml += `<div class="mt-2 d-flex flex-wrap gap-2">
                <button type="button" class="btn btn-outline-success btn-sm py-0 px-2" style="font-size: 0.8rem;" data-apply-suggested="${data.minimum}">
                    Điền mức tối thiểu (${money.format(data.minimum)})
                </button>
                <button type="button" class="btn btn-outline-primary btn-sm py-0 px-2" style="font-size: 0.8rem;" data-apply-suggested="${data.maximum}">
                    Điền tối đa khung (${money.format(data.maximum)})
                </button>
            </div></div>`;
            hint.innerHTML = infoHtml;

            hint.querySelectorAll('[data-apply-suggested]').forEach(btn => {
                btn.addEventListener('click', e => {
                    e.preventDefault();
                    salary.value = formatCommas(btn.dataset.applySuggested);
                    salary.dispatchEvent(new Event('input', { bubbles: true }));
                });
            });
        } else if (useCustom) {
            hint.textContent = `Lương ngoài khung: ${money.format(data.minimum)} – tối đa ${money.format(effectiveMax)} VNĐ/tháng (${capSourceLabel}) · Thâm niên: ${data.tenureMonths} tháng.`;
        } else {
            hint.textContent = 'Khung lương: ' + money.format(data.minimum) + ' – ' + money.format(data.maximum) + ' VNĐ/tháng · Thâm niên: ' + data.tenureMonths + ' tháng.';
        }
    }

    function setEducation(form, education) {
        const select = form?.elements.TrinhDo;
        if (!select) return;
        if (education && !Array.from(select.options).some(option => option.value === education))
            select.add(new Option(education + ' (theo hồ sơ)', education));
        select.value = education;
    }

    async function refresh(form) {
        const hint = form?.querySelector('[data-salary-band]');
        if (!hint) return;
        requests.get(form)?.abort();
        const request = new AbortController();
        requests.set(form, request);
        const salary = field(form, 'Contract.LuongCoBan', 'salary');
        const amendment = form.matches('[data-salary-amendment-form]');
        const probation = !amendment && form.elements['Contract.HinhThucHopDong']?.value === 'THU_VIEC';
        salary.readOnly = probation;
        salary.removeAttribute('max');
        salary.dataset.customCapActive = 'false';
        salary.min = '1';
        salary.setCustomValidity('');
        if (probation) {
            salary.value = '';
            const wrapper = form.querySelector('[data-custom-salary-wrapper]');
            const toggle = form.querySelector('[data-custom-salary-toggle]');
            if (wrapper) wrapper.hidden = true;
            if (toggle) { toggle.checked = false; toggle.disabled = true; }
        }
        const changingPosition = form.querySelector('[data-amendment-change-position]')?.checked;
        const position = amendment && !changingPosition ? '' : field(form, 'PositionId', 'positionId')?.value;
        const education = field(form, 'TrinhDo', 'education')?.value || '';
        const start = field(form, 'Contract.NgayBatDau', 'effectiveDate')?.value;
        hint.classList.remove('text-danger');
        if ((!position && (!amendment || changingPosition)) || !start || (!amendment && !education)) {
            lastQuotes.delete(form);
            hint.textContent = amendment ? 'Chọn chức vụ, trình độ và ngày hiệu lực để xem khung lương.' : '';
            return;
        }
        hint.textContent = 'Đang tra khung lương…';
        const query = new URLSearchParams({ education, startDate: start });
        if (position) query.set('positionId', position);
        const employee = field(form, 'EmployeeId', 'employeeId')?.value;
        if (employee && employee !== '0') query.set('employeeId', employee);
        try {
            const response = await fetch('/HopDong/SalaryQuote?' + query, { signal: request.signal, headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            const json = response.headers.get('content-type')?.includes('application/json');
            const data = json ? await response.json() : { message: await response.text() };
            if (requests.get(form) !== request || !form.isConnected) return;
            if (!response.ok) throw new Error(data.message || 'Không thể tra khung lương. Kiểm tra lại dữ liệu.');
            lastQuotes.set(form, data);
            applyBandLimits(form, data);
        } catch (error) {
            if (error.name === 'AbortError' || requests.get(form) !== request) return;
            lastQuotes.delete(form);
            hint.textContent = error.message || 'Không thể tải khung lương. Vui lòng thử lại.';
            hint.classList.add('text-danger');
            salary.setCustomValidity('Chưa tra được khung lương. Kiểm tra chức vụ, trình độ và ngày hiệu lực.');
        }
    }

    async function loadAmendments(region) {
        region.setAttribute('aria-busy', 'true');
        try {
            const response = await fetch(region.dataset.salaryAmendmentsUrl, { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            if (!response.ok || response.redirected) throw new Error('Không thể tải phụ lục. Kiểm tra quyền truy cập và thử lại.');
            const html = await response.text();
            if (!region.isConnected) return;
            region.innerHTML = html;
            const countHost = region.querySelector('[data-amendments-count]');
            const chip = region.closest('.contract-modal-body')?.querySelector('[data-contract-amendments-chip]');
            if (countHost && chip) {
                const count = Number(countHost.dataset.amendmentsCount) || 0;
                chip.textContent = count > 0 ? `${count} phụ lục` : 'Chưa có';
                chip.classList.toggle('tab-chip--primary', count > 0);
                chip.classList.toggle('tab-chip--muted', count === 0);
            }
            init(region);
        } catch (error) {
            region.replaceChildren();
            const message = document.createElement('p');
            message.className = 'text-danger';
            message.textContent = error.message;
            const retry = document.createElement('button');
            retry.type = 'button'; retry.className = 'btn btn-outline-secondary btn-sm'; retry.textContent = 'Tải lại phụ lục';
            retry.addEventListener('click', () => loadAmendments(region));
            region.append(message, retry);
        } finally { region.removeAttribute('aria-busy'); }
    }

    function init(container = document) {
        const forms = container.matches?.('form') ? [container] : container.querySelectorAll('form');
        forms.forEach(form => {
            const salary = field(form, 'Contract.LuongCoBan', 'salary');
            if (salary && salary.value) {
                salary.value = formatCommas(salary.value);
                validateSalaryInput(salary);
            }
            if (form.querySelector('[data-salary-band]')) refresh(form);
        });
        container.querySelectorAll('[data-salary-amendments-url]').forEach(loadAmendments);
    }

    const salarySelector = '#contractLuongCoBan, [id$="contractLuongCoBan"], [data-salary-amendment-form] input[name="salary"], [id$="_salary"]';

    document.addEventListener('input', event => {
        const input = event.target;
        if (!input || !input.matches(salarySelector)) return;
        const cursor = input.selectionStart || 0;
        const oldVal = input.value || '';
        const digitsBefore = oldVal.slice(0, cursor).replace(/\D/g, '').length;
        const digits = oldVal.replace(/\D/g, '').slice(0, 12);
        if (!digits) {
            input.value = '';
            validateSalaryInput(input);
            return;
        }
        const formatted = digits.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
        input.value = formatted;
        let newCursor = formatted.length;
        let count = 0;
        for (let i = 0; i < formatted.length; i++) {
            if (/\d/.test(formatted[i])) count++;
            if (count >= digitsBefore) { newCursor = i + 1; break; }
        }
        if (cursor === 0) newCursor = 0;
        input.setSelectionRange(newCursor, newCursor);
        validateSalaryInput(input);
    });

    document.addEventListener('keydown', event => {
        const input = event.target;
        if (!input || !input.matches(salarySelector)) return;
        if (event.key === 'Backspace' && input.selectionStart === input.selectionEnd) {
            const pos = input.selectionStart;
            if (pos > 0 && input.value[pos - 1] === ',') {
                event.preventDefault();
                const val = input.value;
                input.value = val.slice(0, pos - 2) + val.slice(pos);
                const newPos = Math.max(0, pos - 2);
                input.setSelectionRange(newPos, newPos);
                input.dispatchEvent(new Event('input', { bubbles: true }));
            }
        }
    });

    document.addEventListener('change', async event => {
        const form = event.target.closest('form');
        if (!form?.querySelector('[data-salary-band]')) return;
        if (event.target.name === 'effectiveDate') {
            const val = event.target.value;
            if (val) {
                const parts = val.split('-');
                if (parts.length === 3 && parts[2] !== '01') {
                    event.target.setCustomValidity('Phụ lục chỉ áp dụng ngày 01 của tháng.');
                    event.target.reportValidity();
                } else {
                    event.target.setCustomValidity('');
                }
            }
        }
        if (event.target.matches('[data-custom-salary-toggle]')) {
            const cachedQuote = lastQuotes.get(form);
            if (cachedQuote) applyBandLimits(form, cachedQuote);
            else refresh(form);
        }
        if (event.target.matches('[data-amendment-change-position]')) {
            form.elements.positionId.disabled = !event.target.checked;
            form.elements.departmentId.disabled = !event.target.checked;
            refresh(form);
        }
        if (['PositionId', 'TrinhDo', 'Contract.NgayBatDau', 'Contract.HinhThucHopDong', 'effectiveDate', 'positionId'].includes(event.target.name)) refresh(form);
        if (form.matches('[data-salary-amendment-form]') && event.target.name === 'departmentId') {
            const select = form.elements.positionId;
            const department = event.target.value;
            const request = String((Number(form.dataset.departmentRequest) || 0) + 1);
            form.dataset.departmentRequest = request;
            select.replaceChildren(new Option('Đang tải chức vụ…', ''));
            refresh(form);
            try {
                const response = await fetch('/ChucVu/GetByDepartment?departmentId=' + encodeURIComponent(department));
                if (!response.ok) throw new Error();
                const data = await response.json();
                if (form.dataset.departmentRequest !== request) return;
                select.replaceChildren(new Option('-- Chọn chức vụ --', ''));
                data.forEach(item => select.add(new Option(item.tenChucVu, item.maChucVu)));
            } catch {
                if (form.dataset.departmentRequest === request) select.replaceChildren(new Option('Không thể tải chức vụ. Chọn lại phòng ban.', ''));
            }
        }
    });
    document.addEventListener('reset', event => {
        if (event.target.querySelector('[data-salary-band]')) setTimeout(() => refresh(event.target), 0);
    });
    document.addEventListener('submit', async event => {
        const form = event.target;
        if (!form.matches('[data-salary-amendment-form]')) return;
        event.preventDefault();
        const salaryInput = field(form, 'Contract.LuongCoBan', 'salary');
        if (salaryInput) validateSalaryInput(salaryInput);
        if (form.dataset.submitting === 'true' || !form.reportValidity()) return;
        const error = form.querySelector('[data-amendment-error]');
        const submit = form.querySelector('[type="submit"]');
        error.classList.add('d-none');
        form.dataset.submitting = 'true'; submit.disabled = true; form.setAttribute('aria-busy', 'true');
        try {
            const formData = new FormData(form);
            if (formData.has('salary')) {
                formData.set('salary', formData.get('salary').toString().replace(/,/g, '').trim());
            }
            const response = await fetch(form.action, { method: 'POST', body: formData, headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            const json = response.headers.get('content-type')?.includes('application/json');
            const data = json ? await response.json() : { message: await response.text() };
            if (!response.ok || !data.success) throw new Error(data.message || 'Không thể lưu phụ lục. Vui lòng thử lại.');
            const region = form.closest('[data-salary-amendments-url]');
            await loadAmendments(region);
            const notice = document.createElement('p'); notice.className = 'alert alert-success'; notice.setAttribute('role', 'status');
            notice.textContent = data.message || 'Đã lưu phụ lục.';
            region.prepend(notice);
            notice.scrollIntoView({ block: 'nearest' });
        } catch (failure) {
            error.textContent = failure.message || 'Mất kết nối. Vui lòng thử lại.';
            error.classList.remove('d-none'); error.focus();
        } finally { form.dataset.submitting = 'false'; submit.disabled = false; form.removeAttribute('aria-busy'); }
    });
    document.addEventListener('click', event => {
        const link = event.target.closest('[data-amendment-promotion]');
        if (!link) return;
        event.preventDefault();
        const region = link.closest('[data-salary-amendments-url]');
        openPromotionPopup(link.dataset.promotionUrl, region);
    });
    window.SalaryContract = { init, refresh, setEducation, formatCommas };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => init());
    else init();
})();
