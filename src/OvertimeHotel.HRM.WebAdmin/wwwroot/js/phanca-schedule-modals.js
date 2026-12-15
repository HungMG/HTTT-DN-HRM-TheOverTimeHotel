    function changeModalCalMonth(delta) {
        modalCalMonth += delta;
        if (modalCalMonth > 12) {
            modalCalMonth = 1;
            modalCalYear++;
        } else if (modalCalMonth < 1) {
            modalCalMonth = 12;
            modalCalYear--;
        }
        renderModalCalendar();
    }

    function renderModalCalendar() {
        const monthLabel = document.getElementById('modalCalMonthLabel');
        if (monthLabel) {
            const mStr = modalCalMonth < 10 ? '0' + modalCalMonth : modalCalMonth;
            monthLabel.textContent = `Tháng ${mStr} / ${modalCalYear}`;
        }

        const grid = document.getElementById('modalCalGridContainer');
        if (!grid) return;
        grid.innerHTML = '';

        const firstDay = new Date(modalCalYear, modalCalMonth - 1, 1);
        let startDayOfWeek = firstDay.getDay(); // 0: Sun, 1: Mon...
        let mondayOffset = (startDayOfWeek === 0) ? 6 : (startDayOfWeek - 1);

        const daysInMonth = new Date(modalCalYear, modalCalMonth, 0).getDate();
        const daysInPrevMonth = new Date(modalCalYear, modalCalMonth - 1, 0).getDate();

        // 1. Ngày của tháng trước (lót đệm)
        for (let i = mondayOffset - 1; i >= 0; i--) {
            const prevDay = daysInPrevMonth - i;
            const prevMonth = modalCalMonth === 1 ? 12 : modalCalMonth - 1;
            const prevYear = modalCalMonth === 1 ? modalCalYear - 1 : modalCalYear;
            const prevDateStr = formatDateStr(prevYear, prevMonth, prevDay);

            const cell = createCalCell(prevDay, prevDateStr, true);
            grid.appendChild(cell);
        }

        // 2. Ngày của tháng hiện tại
        for (let d = 1; d <= daysInMonth; d++) {
            const dateStr = formatDateStr(modalCalYear, modalCalMonth, d);
            const cell = createCalCell(d, dateStr, false);
            grid.appendChild(cell);
        }

        // 3. Ngày của tháng kế tiếp (lót đệm cho đủ tuần)
        const totalRendered = mondayOffset + daysInMonth;
        const remainder = totalRendered % 7 === 0 ? 0 : 7 - (totalRendered % 7);
        for (let n = 1; n <= remainder; n++) {
            const nextMonth = modalCalMonth === 12 ? 1 : modalCalMonth + 1;
            const nextYear = modalCalMonth === 12 ? modalCalYear + 1 : modalCalYear;
            const nextDateStr = formatDateStr(nextYear, nextMonth, n);

            const cell = createCalCell(n, nextDateStr, true);
            grid.appendChild(cell);
        }

        syncModalSelectedDatesUI();
    }

    function formatDateStr(y, m, d) {
        const mStr = m < 10 ? '0' + m : '' + m;
        const dStr = d < 10 ? '0' + d : '' + d;
        return `${y}-${mStr}-${dStr}`;
    }

    function createCalCell(dayNum, dateStr, isOtherMonth) {
        const cell = document.createElement('div');
        cell.className = 'modal-cal-day-cell';
        if (isOtherMonth) cell.classList.add('is-other-month');
        if (dateStr === TODAY_STR) cell.classList.add('is-today');
        if (modalSelectedDates.has(dateStr)) cell.classList.add('is-selected');

        const isPast = dateStr < TODAY_STR;
        if (isPast) {
            cell.classList.add('is-past');
            cell.style.opacity = '0.35';
            cell.style.cursor = 'not-allowed';
            cell.title = 'Ngày quá khứ (không thể chọn)';
        }

        // Đèn báo ca: tra theo lưới 42 ngày (phancaCalendarData.shifts), không dùng
        // WEEK_SHIFTS_DATA vì dữ liệu đó chỉ chứa 1 tuần.
        const monthShifts = getModalMonthShifts(dateStr);
        if (monthShifts.length > 0) {
            const dot = document.createElement('span');
            dot.className = 'cal-dot';
            cell.appendChild(dot);
            if (!isPast) {
                cell.title = `${monthShifts.length} ca trực ngày ${dateStr}`;
            }
        }

        const text = document.createElement('span');
        text.textContent = dayNum;
        cell.appendChild(text);

        if (!isPast) {
            cell.onclick = function () {
                toggleModalDate(dateStr);
            };
        }

        return cell;
    }

    function toggleModalDate(dateStr) {
        if (dateStr < TODAY_STR) {
            showQuickToast('⚠️ Không thể chọn ngày trong quá khứ (' + dateStr + ').');
            return;
        }

        if (modalSelectedDates.has(dateStr)) {
            modalSelectedDates.delete(dateStr);
        } else {
            modalSelectedDates.add(dateStr);
        }
        const firstDate = Array.from(modalSelectedDates)[0] || '';
        const inputNgay = document.getElementById('inputNgayLamViecModal');
        if (inputNgay) inputNgay.value = firstDate;

        renderModalCalendar();
        onModalDateChanged();
    }

    function clearModalSelectedDates() {
        modalSelectedDates.clear();
        const inputNgay = document.getElementById('inputNgayLamViecModal');
        if (inputNgay) inputNgay.value = '';

        renderModalCalendar();
        onModalDateChanged();
    }

    function selectModalDateSingle(dateStr) {
        if (dateStr < TODAY_STR) {
            showQuickToast('⚠️ Không thể chọn ngày trong quá khứ (' + dateStr + ').');
            return;
        }

        modalSelectedDates.clear();
        modalSelectedDates.add(dateStr);
        document.getElementById('inputNgayLamViecModal').value = dateStr;

        const parts = dateStr.split('-').map(Number);
        modalCalYear = parts[0];
        modalCalMonth = parts[1];

        renderModalCalendar();
        onModalDateChanged();
    }

    function selectModalWeekdaysRange() {
        modalSelectedDates.clear();
        const start = new Date(WEEK_START_STR);
        for (let i = 0; i < 5; i++) {
            const cur = new Date(start);
            cur.setDate(start.getDate() + i);
            const dStr = formatDateStr(cur.getFullYear(), cur.getMonth() + 1, cur.getDate());
            if (dStr >= TODAY_STR) {
                modalSelectedDates.add(dStr);
            }
        }
        const first = Array.from(modalSelectedDates)[0] || '';
        document.getElementById('inputNgayLamViecModal').value = first;
        renderModalCalendar();
        onModalDateChanged();
    }

    function selectModalFullWeekRange() {
        modalSelectedDates.clear();
        const start = new Date(WEEK_START_STR);
        for (let i = 0; i < 7; i++) {
            const cur = new Date(start);
            cur.setDate(start.getDate() + i);
            const dStr = formatDateStr(cur.getFullYear(), cur.getMonth() + 1, cur.getDate());
            if (dStr >= TODAY_STR) {
                modalSelectedDates.add(dStr);
            }
        }
        const first = Array.from(modalSelectedDates)[0] || '';
        document.getElementById('inputNgayLamViecModal').value = first;
        renderModalCalendar();
        onModalDateChanged();
    }

    // Tra ca trực của 1 ngày theo lưới 42 ngày (không giới hạn ở tuần hiện tại)
    function getModalMonthShifts(dateStr) {
        const all = (window.phancaCalendarData && window.phancaCalendarData.shifts) || [];
        return all.filter(s => s.ngayLamViec === dateStr);
    }

    // "Ca Sáng (Morning Shift)" -> "Ca Sáng" cho gọn badge trong bảng nhân sự
    function shortShiftName(tenCa) {
        if (!tenCa) return '';
        return tenCa.includes('(') ? tenCa.split('(')[0].trim() : tenCa;
    }

    // Sắc thái của ca ('morning' | 'afternoon' | 'night' | 'office') do MÁY CHỦ
    // gửi xuống trong trường `sacThai`, lấy từ CaLamViec.SacThaiCa — nơi duy nhất
    // đọc LoaiCa. Cố ý không suy lại từ tên ca: tên ca là dữ liệu người dùng đặt
    // và sửa được, dò chữ Hán-Việt trong đó là đoán mò. Ca thứ tư trở đi (Ca Hành
    // Chính) từng bị đoán nhầm thành ca đêm / ca sáng vì lý do đó.
    function getShiftBadgeClassByKind(kind) {
        if (kind === 'office') return 'phanca-shift-badge-hanhchinh';
        if (kind === 'night') return 'phanca-shift-badge-dem';
        if (kind === 'afternoon') return 'phanca-shift-badge-chieu';
        return 'phanca-shift-badge-sang';
    }

    // Icon đặc trưng của từng ca, tô đúng sắc thái thay vì dùng chung text-primary
    function getShiftIconClassByKind(kind) {
        if (kind === 'office') return 'bi-briefcase-fill text-teal';
        if (kind === 'night') return 'bi-moon-stars-fill text-warning';
        if (kind === 'afternoon') return 'bi-cloud-sun-fill text-warning';
        return 'bi-brightness-high-fill text-primary';
    }

    const MODAL_DAY_NAMES = ['Chủ nhật', 'Thứ 2', 'Thứ 3', 'Thứ 4', 'Thứ 5', 'Thứ 6', 'Thứ 7'];

    function formatModalDateLabel(dateStr, short) {
        const parts = dateStr.split('-').map(Number);
        const dt = new Date(parts[0], parts[1] - 1, parts[2]);
        const dmy = `${parts[2] < 10 ? '0' + parts[2] : parts[2]}/${parts[1] < 10 ? '0' + parts[1] : parts[1]}`;
        return short ? `${MODAL_DAY_NAMES[dt.getDay()]} ${dmy}` : `${MODAL_DAY_NAMES[dt.getDay()]}, ${dmy}/${parts[0]}`;
    }

    function syncModalSelectedDatesUI() {
        const hiddenContainer = document.getElementById('modalHiddenDatesContainer');
        if (hiddenContainer) {
            hiddenContainer.innerHTML = '';
            modalSelectedDates.forEach(d => {
                const input = document.createElement('input');
                input.type = 'hidden';
                input.name = 'DanhSachNgayLamViec';
                input.value = d;
                hiddenContainer.appendChild(input);
            });
        }

        const datesArr = Array.from(modalSelectedDates).sort();

        // Chip ngày đã chọn — hiển thị trực tiếp nơi chọn, có nút bỏ ngày
        const chips = document.getElementById('modalSelectedDateChips');
        if (chips) {
            chips.innerHTML = '';
            if (datesArr.length === 0) {
                const empty = document.createElement('span');
                empty.className = 'phanca-date-chip-empty';
                empty.textContent = 'Chưa chọn ngày nào — bấm vào lịch để chọn';
                chips.appendChild(empty);
            } else {
                datesArr.forEach(d => {
                    const chip = document.createElement('span');
                    chip.className = 'phanca-date-chip';
                    chip.title = formatModalDateLabel(d, false);

                    const label = document.createElement('span');
                    label.textContent = formatModalDateLabel(d, true);
                    chip.appendChild(label);

                    const removeBtn = document.createElement('button');
                    removeBtn.type = 'button';
                    removeBtn.className = 'phanca-date-chip-remove';
                    removeBtn.innerHTML = '<i class="bi bi-x-lg"></i>';
                    removeBtn.title = 'Bỏ ngày ' + formatModalDateLabel(d, false);
                    removeBtn.onclick = function (ev) {
                        ev.stopPropagation();
                        toggleModalDate(d);
                    };
                    chip.appendChild(removeBtn);

                    chips.appendChild(chip);
                });
            }
        }

        // Tóm tắt ngày ngay trên thanh cấu hình
        const dateText = document.getElementById('modalSelectedDateText');
        if (dateText) {
            if (datesArr.length === 0) {
                dateText.textContent = 'Chưa chọn ngày nào';
            } else if (datesArr.length === 1) {
                dateText.textContent = 'Đang chọn: ' + formatModalDateLabel(datesArr[0], false);
            } else {
                const first = datesArr[0].split('-').slice(1).reverse().join('/');
                const last = datesArr[datesArr.length - 1].split('-').slice(1).reverse().join('/');
                dateText.textContent = `${datesArr.length} ngày (${first} → ${last})`;
            }
        }
    }

    // =========================================================================
    // 📒 SỔ NHẬT KÝ CHẤM CÔNG CÁ NHÂN TRỰC TIẾP TỪ MA TRẬN PHÂN CA
    // =========================================================================
    let currentJournalEmpId = null;
    const CURRENT_WEEK_START_ISO = _phancaCfg.weekStartStr || '';
    const CURRENT_WEEK_END_ISO = _phancaCfg.weekEndStr || '';

    function formatIsoDateLocal(d) {
        const y = d.getFullYear();
        const m = String(d.getMonth() + 1).padStart(2, '0');
        const day = String(d.getDate()).padStart(2, '0');
        return `${y}-${m}-${day}`;
    }

    function computeJournalRange(mode) {
        if (mode === 'week') {
            return { from: CURRENT_WEEK_START_ISO, to: CURRENT_WEEK_END_ISO };
        }
        const refParts = CURRENT_WEEK_END_ISO.split('-').map(Number);
        const refDate = new Date(refParts[0], refParts[1] - 1, refParts[2]);
        if (mode === 'month') {
            const first = new Date(refDate.getFullYear(), refDate.getMonth(), 1);
            const last = new Date(refDate.getFullYear(), refDate.getMonth() + 1, 0);
            return { from: formatIsoDateLocal(first), to: formatIsoDateLocal(last) };
        }
        // 30d
        const end = new Date();
        const start = new Date(end.getTime() - 29 * 86400000);
        return { from: formatIsoDateLocal(start), to: formatIsoDateLocal(end) };
    }

    // Hàm mở popup Sổ nhật ký chấm công và giờ công cá nhân khi bấm vào tên nhân viên trên Ma trận hoặc Agenda
    function viewEmployeeSchedule(empId, empName, tenPhongBan, tenChucVu, avatarColor) {
        currentJournalEmpId = empId;

        const nameEl = document.getElementById('empModalName');
        const deptRoleEl = document.getElementById('empModalDeptRole');
        const avatarEl = document.getElementById('empModalAvatar');
        const fullLink = document.getElementById('empJournalFullLink');
        const profileLink = document.getElementById('empJournalProfileLink');

        if (nameEl) nameEl.textContent = empName || ('NV #' + empId);
        if (deptRoleEl) {
            deptRoleEl.textContent = tenChucVu
                ? `${tenPhongBan || 'Khách sạn'} • ${tenChucVu}`
                : (tenPhongBan || 'Khách sạn');
        }
        if (avatarEl) {
            avatarEl.textContent = (empName && empName.trim().length > 0) ? empName.trim().charAt(0).toUpperCase() : 'N';
            if (avatarColor && avatarColor.startsWith('#')) {
                avatarEl.style.background = avatarColor;
            }
        }
        if (fullLink) {
            fullLink.href = `/ChamCong?nhanVienId=${encodeURIComponent(empId)}&tuNgay=${encodeURIComponent(CURRENT_WEEK_START_ISO)}&denNgay=${encodeURIComponent(CURRENT_WEEK_END_ISO)}`;
        }
        if (profileLink) {
            profileLink.href = `/NhanVien?employeeId=${encodeURIComponent(empId)}`;
        }

        // Reset nút chọn khoảng thời gian về "Tuần đang xem"
        document.querySelectorAll('.emp-journal-range-btn').forEach(b => {
            const active = b.dataset.range === 'week';
            b.classList.toggle('btn-primary', active);
            b.classList.toggle('fw-bold', active);
            b.classList.toggle('btn-light', !active);
        });

        const modalEl = document.getElementById('modalEmployeeSchedule');
        if (modalEl) {
            bootstrap.Modal.getOrCreateInstance(modalEl).show();
        }

        loadEmployeeAttendanceJournal(empId, 'week');
    }

    function openEmployeeScheduleFromElement(event, el) {
        if (event && event.target && event.target.closest('button, a, form, input, select, textarea')) {
            return;
        }
        if (!el || !el.dataset) return;
        const empId = parseInt(el.dataset.empId || '', 10);
        if (!Number.isFinite(empId) || empId <= 0) return;
        viewEmployeeSchedule(
            empId,
            el.dataset.empFullname || '',
            el.dataset.empDept || '',
            el.dataset.empRole || '',
            el.dataset.empColor || ''
        );
    }

    function switchEmpJournalRange(mode, btnEl) {
        document.querySelectorAll('.emp-journal-range-btn').forEach(b => {
            const active = b.dataset.range === mode;
            b.classList.toggle('btn-primary', active);
            b.classList.toggle('fw-bold', active);
            b.classList.toggle('btn-light', !active);
        });
        if (currentJournalEmpId) {
            loadEmployeeAttendanceJournal(currentJournalEmpId, mode);
        }
    }

    // Hàm gọi API GET /PhanCa/GetEmployeeAttendanceJournalAjax để nạp giờ công, OT, sự kiện và đổi ca vào popup
    async function loadEmployeeAttendanceJournal(empId, mode) {
        const tbody = document.getElementById('empJournalTableBody');
        const rangeLabel = document.getElementById('empJournalRangeLabel');
        const fullLink = document.getElementById('empJournalFullLink');
        if (!tbody) return;

        const { from, to } = computeJournalRange(mode);
        if (fullLink) {
            fullLink.href = `/ChamCong?nhanVienId=${encodeURIComponent(empId)}&tuNgay=${encodeURIComponent(from)}&denNgay=${encodeURIComponent(to)}`;
        }

        tbody.innerHTML = '<tr><td colspan="6" class="text-center py-4 text-muted"><span class="spinner-border spinner-border-sm me-2 text-primary"></span>Đang nạp sổ nhật ký chấm công...</td></tr>';

        try {
            const res = await fetch(`/PhanCa/GetEmployeeAttendanceJournalAjax?maNhanVien=${encodeURIComponent(empId)}&fromDate=${encodeURIComponent(from)}&toDate=${encodeURIComponent(to)}`);
            const data = await res.json();

            if (!data || !data.success) {
                tbody.innerHTML = `<tr><td colspan="6" class="text-center py-4 text-danger"><i class="bi bi-exclamation-triangle me-1"></i>${escapeDinhBienHtml(data?.message || 'Không thể tải sổ chấm công.')}</td></tr>`;
                return;
            }

            if (rangeLabel && data.range?.label) rangeLabel.textContent = data.range.label;

            const s = data.summary || {};
            const setTxt = (id, val) => { const el = document.getElementById(id); if (el) el.textContent = val; };
            setTxt('empKpiTongCa', s.tongCa ?? 0);
            setTxt('empKpiDungGio', s.soDungGio ?? 0);
            setTxt('empKpiViPham', s.soViPham ?? ((s.soDiTre ?? 0) + (s.soVeSom ?? 0)));
            setTxt('empKpiVangMat', s.soVangMat ?? 0);
            setTxt('empKpiGioOt', `${s.tongGioLamThucTe ?? 0}h · +${s.tongGioOt ?? 0}h OT`);
            const evCount = s.soLuotSuKien ?? 0;
            const evHoursTxt = (s.tongGioSuKienXacNhan ?? 0) > 0
                ? `${s.tongGioSuKienXacNhan}h thực tế`
                : ((s.tongGioSuKienDuKien ?? 0) > 0 ? `${s.tongGioSuKienDuKien}h DK` : '0h');
            setTxt('empKpiSuKien', evCount > 0 ? `${evCount} SK · ${evHoursTxt}` : '0 SK');

            const swapSubEl = document.getElementById('empKpiDoiCaSub');
            if (swapSubEl) {
                const swapDone = s.soLuotDoiCa ?? 0;
                const swapWait = s.soDoiCaDangCho ?? 0;
                const swapParts = [];
                if (swapDone > 0) swapParts.push(`${swapDone} đổi ca`);
                if (swapWait > 0) swapParts.push(`${swapWait} chờ đổi`);
                if (swapParts.length > 0) {
                    swapSubEl.textContent = swapParts.join(' · ');
                    swapSubEl.classList.remove('d-none');
                } else {
                    swapSubEl.textContent = '';
                    swapSubEl.classList.add('d-none');
                }
            }

            const items = data.items || [];
            if (items.length === 0) {
                tbody.innerHTML = '<tr><td colspan="6" class="text-center py-4 text-muted"><i class="bi bi-calendar-x fs-4 d-block mb-1 text-secondary"></i>Không có lượt phân ca / chấm công nào trong khoảng thời gian này.</td></tr>';
                return;
            }

            const statusBadge = function (st, tenNghiPhep) {
                switch (st) {
                    case 'DUNG_GIO': return '<span class="badge bg-success-subtle text-success border border-success-subtle rounded-pill px-2.5 py-1"><i class="bi bi-check-circle-fill me-1"></i>Đúng giờ</span>';
                    case 'DI_TRE': return '<span class="badge bg-warning-subtle text-warning-emphasis border border-warning-subtle rounded-pill px-2.5 py-1"><i class="bi bi-clock-fill me-1"></i>Đi trễ</span>';
                    case 'VE_SOM': return '<span class="badge bg-warning-subtle text-warning-emphasis border border-warning-subtle rounded-pill px-2.5 py-1"><i class="bi bi-box-arrow-right me-1"></i>Về sớm</span>';
                    case 'TRE_VA_SOM': return '<span class="badge bg-danger-subtle text-danger border border-danger-subtle rounded-pill px-2.5 py-1"><i class="bi bi-exclamation-circle-fill me-1"></i>Trễ &amp; sớm</span>';
                    case 'DANG_LAM': return '<span class="badge bg-primary-subtle text-primary border border-primary-subtle rounded-pill px-2.5 py-1"><i class="bi bi-activity me-1"></i>Đang làm việc</span>';
                    case 'NGHI_DA_DUYET': return '<span class="badge bg-info-subtle text-info-emphasis border border-info-subtle rounded-pill px-2.5 py-1"><i class="bi bi-calendar-check me-1"></i>' + escapeDinhBienHtml(tenNghiPhep || 'Nghỉ phép đã duyệt') + '</span>';
                    case 'VANG_MAT': return '<span class="badge bg-danger text-white rounded-pill px-2.5 py-1"><i class="bi bi-x-circle-fill me-1"></i>Vắng mặt</span>';
                    case 'CHUA_CHECKIN': return '<span class="badge bg-secondary-subtle text-secondary border rounded-pill px-2.5 py-1"><i class="bi bi-hourglass-split me-1"></i>Chưa check-in</span>';
                    default: return '<span class="badge bg-light text-secondary border rounded-pill px-2.5 py-1"><i class="bi bi-calendar2 me-1"></i>Chưa đến giờ</span>';
                }
            };

            const expBadge = function (gtStatus, gtMa) {
                if (!gtStatus) return '';
                const map = {
                    'CHO_QUAN_LY': { txt: 'Giải trình: Chờ QL', cls: 'bg-warning-subtle text-warning-emphasis border-warning-subtle' },
                    'CHO_HR': { txt: 'Giải trình: Chờ HR', cls: 'bg-info-subtle text-info-emphasis border-info-subtle' },
                    'DA_DUYET': { txt: 'Giải trình: Đã duyệt', cls: 'bg-success-subtle text-success border-success-subtle' },
                    'TU_CHOI': { txt: 'Giải trình: Từ chối', cls: 'bg-danger-subtle text-danger border-danger-subtle' }
                };
                const m = map[gtStatus];
                if (!m) return '';
                return `<div class="mt-1"><a href="/GiaiTrinhChamCong" class="badge border text-decoration-none ${m.cls}" style="font-size: 0.66rem;" title="Mã giải trình #${gtMa}"><i class="bi bi-file-earmark-text me-1"></i>${m.txt}</a></div>`;
            };

            tbody.innerHTML = items.map(function (it) {
                const checkHtml = (it.gioCheckIn || it.gioCheckOut)
                    ? `<div class="fw-bold font-monospace text-dark">${escapeDinhBienHtml(it.gioCheckIn || '--:--')} <span class="text-muted">&rarr;</span> ${escapeDinhBienHtml(it.gioCheckOut || '--:--')}</div>` +
                      `<div class="text-muted" style="font-size: 0.68rem;">${it.soGioThucTe != null ? it.soGioThucTe + 'h' : 'Chưa check-out'}${it.phuongThuc ? ' · ' + escapeDinhBienHtml(it.phuongThuc) : ''}</div>`
                    : '<span class="text-muted fst-italic" style="font-size: 0.74rem;">Chưa quẹt thẻ</span>';

                const metrics = [];
                if (it.phutDiTre > 0) metrics.push(`<span class="badge bg-warning-subtle text-warning-emphasis border border-warning-subtle">Trễ ${it.phutDiTre}p</span>`);
                if (it.phutVeSom > 0) metrics.push(`<span class="badge bg-warning-subtle text-warning-emphasis border border-warning-subtle">Sớm ${it.phutVeSom}p</span>`);
                if (it.gioTangCaOt > 0) metrics.push(`<span class="badge bg-danger text-white">+${it.gioTangCaOt}h OT</span>`);
                else if (it.gioTangCaDuKien > 0) metrics.push(`<span class="badge bg-danger-subtle text-danger border border-danger-subtle">DK +${it.gioTangCaDuKien}h OT</span>`);
                const metricsHtml = metrics.length > 0 ? `<div class="d-flex flex-wrap justify-content-center gap-1">${metrics.join('')}</div>` : '<span class="text-muted">—</span>';

                const evs = Array.isArray(it.suKiens) ? it.suKiens : [];
                const eventCellHtml = evs.length === 0
                    ? '<span class="text-muted opacity-50">—</span>'
                    : evs.map(function (ev) {
                        const hrBadge = ev.gioThucTe != null
                            ? `<span class="badge bg-success-subtle text-success border border-success-subtle" style="font-size:0.64rem;">${ev.gioThucTe}h thực tế</span>`
                            : `<span class="badge bg-light text-secondary border" style="font-size:0.64rem;">${ev.gioDuKien}h dự kiến</span>`;
                        const titleEl = CAN_VIEW_EVENT_MODULE
                            ? `<a href="${escapeDinhBienHtml(ev.chiTietUrl)}" class="fw-bold text-decoration-none" style="color:#5b21b6;font-size:0.75rem;" title="${escapeDinhBienHtml(ev.tenDuAn)}">${escapeDinhBienHtml(ev.tenDuAn)}</a>`
                            : `<span class="fw-bold" style="color:#5b21b6;font-size:0.75rem;">${escapeDinhBienHtml(ev.tenDuAn)}</span>`;
                        return `<div class="p-1.5 rounded-2 mb-1" style="background:#faf5ff;border:1px solid #ddd6fe;">
                            <div class="d-flex align-items-center gap-1 flex-wrap mb-0.5">
                                <span class="badge rounded-pill px-1.5 py-0.5 fw-bold" style="background:#ede9fe;color:#6d28d9;font-size:0.63rem;"><i class="bi bi-stars me-0.5"></i>${escapeDinhBienHtml(ev.maSuKienCode)}</span>
                                ${hrBadge}
                            </div>
                            <div class="text-truncate" style="max-width:220px;">${titleEl}</div>
                            <div class="text-muted" style="font-size:0.67rem;">${escapeDinhBienHtml(ev.vaiTroDuAn)} · ${escapeDinhBienHtml(ev.khungGioThamGia)}</div>
                        </div>`;
                    }).join('');

                const swaps = Array.isArray(it.doiCas) ? it.doiCas : [];
                const swapHtml = swaps.length === 0 ? '' : swaps.map(function (sw) {
                    const isApproved = sw.trangThai === 'DA_DUYET';
                    const cls = isApproved
                        ? 'bg-info-subtle text-info-emphasis border-info-subtle'
                        : 'bg-warning-subtle text-warning-emphasis border-warning-subtle';
                    const label = isApproved ? 'Đổi ca' : 'Chờ đổi';
                    const tip = `#${sw.maYeuCau} · ${sw.tomTat}${sw.caDoiLabel ? ' · Đổi với ' + sw.caDoiLabel : ''}${sw.lyDo ? ' · Lý do: ' + sw.lyDo : ''}`;
                    return `<div class="mt-1">
                        <a href="/YeuCauDoiCa" class="badge border text-decoration-none d-inline-flex align-items-center gap-1 ${cls}" style="font-size:0.65rem;" title="${escapeDinhBienHtml(tip)}">
                            <i class="bi bi-arrow-left-right"></i><span>${label}: ${escapeDinhBienHtml(sw.tomTat)}</span>
                        </a>
                    </div>`;
                }).join('');

                return `<tr>
                    <td class="ps-3">
                        <div class="fw-bold text-dark">${escapeDinhBienHtml(it.ngayLamViec)}</div>
                        <div class="text-muted" style="font-size: 0.7rem;">${escapeDinhBienHtml(it.thuTrongTuan)}</div>
                    </td>
                    <td>
                        <div class="fw-semibold text-dark">${escapeDinhBienHtml(it.tenCa)}</div>
                        <div class="text-muted font-monospace" style="font-size: 0.7rem;">${escapeDinhBienHtml(it.khungGioCa)}</div>
                        ${swapHtml}
                    </td>
                    <td>${eventCellHtml}</td>
                    <td class="text-center">${checkHtml}</td>
                    <td class="text-center">${metricsHtml}</td>
                    <td class="pe-3 text-end">${statusBadge(it.trangThai, it.tenNghiPhep)}${expBadge(it.giaiTrinhTrangThai, it.giaiTrinhMa)}</td>
                </tr>`;
            }).join('');
        } catch (err) {
            console.error('Lỗi tải sổ nhật ký chấm công:', err);
            tbody.innerHTML = '<tr><td colspan="6" class="text-center py-4 text-danger">Không thể kết nối máy chủ để nạp sổ chấm công.</td></tr>';
        }
    }

    function selectModalShift(maCa) {
        document.getElementById('inputMaCaModal').value = maCa;
        document.querySelectorAll('.modal-shift-option-card').forEach(card => {
            const cardCa = parseInt(card.getAttribute('data-ca-id'));
            if (cardCa === maCa) {
                card.classList.add('active-shift-card');
            } else {
                card.classList.remove('active-shift-card');
            }
        });
    }

    let currentModalShiftFilter = 'all';

    function filterModalEmpByShiftStatus(status) {
        currentModalShiftFilter = status;

        document.querySelectorAll('.modal-filter-shift-btn').forEach(btn => {
            btn.classList.remove('active-filter-pill', 'btn-primary');
            btn.classList.add('btn-light', 'border', 'text-dark');
        });

        const activeBtn = status === 'all' ? document.getElementById('btnFilterAll') :
                          status === 'free' ? document.getElementById('btnFilterFree') :
                          document.getElementById('btnFilterBusy');
        if (activeBtn) {
            activeBtn.classList.remove('btn-light', 'border', 'text-dark');
            activeBtn.classList.add('active-filter-pill');
        }

        const hint = document.getElementById('modalFilterHintText');
        if (hint) {
            if (status === 'free') hint.textContent = 'Đang lọc: Nhân sự chưa có ca ngày này';
            else if (status === 'busy') hint.textContent = 'Đang lọc: Nhân sự đã có ca ngày này';
            else hint.textContent = 'Đang hiển thị tất cả nhân sự';
        }

        filterModalEmployees();
    }

    // Ca trực của 1 nhân sự trong 1 ngày — tra theo lưới 42 ngày
    function findModalEmpShift(empId, dateStr) {
        return getModalMonthShifts(dateStr).find(s => s.maNhanVien === empId) || null;
    }

    // Đồng bộ cache lưới 42 ngày sau thao tác gán/xóa ca nhanh trên ma trận,
    // để lịch tháng + agenda + định biên trong modal phản ánh đúng dữ liệu tức thì.
    function syncModalShiftCache(empId, dateStr, shiftObj) {
        if (!window.phancaCalendarData || !Array.isArray(window.phancaCalendarData.shifts)) return;

        const list = window.phancaCalendarData.shifts;
        const idx = list.findIndex(s => s.maNhanVien === empId && s.ngayLamViec === dateStr);

        if (shiftObj) {
            const existing = idx >= 0 ? list[idx] : null;
            const entry = {
                maPhanCa: shiftObj.maPhanCa || (existing ? existing.maPhanCa : 0),
                maNhanVien: empId,
                hoTen: shiftObj.empName || (existing ? existing.hoTen : ('NV #' + empId)),
                maNhanVienHienThi: shiftObj.empCode || ('NV-' + empId),
                maChucVu: shiftObj.maChucVu ?? (existing ? existing.maChucVu : null),
                tenChucVu: shiftObj.tenChucVu || (existing ? existing.tenChucVu : ''),
                maPhongBan: shiftObj.maPhongBan ?? (existing ? existing.maPhongBan : null),
                tenPhongBan: shiftObj.tenPhongBan || (existing ? existing.tenPhongBan : ''),
                maCa: shiftObj.maCa,
                tenCa: shiftObj.tenCa,
                gioBatDau: shiftObj.gioBatDau || '',
                gioKetThuc: shiftObj.gioKetThuc || '',
                quaDem: !!shiftObj.quaDem,
                // Giữ sắc thái ca trong cache để lịch tháng/roster vừa cập nhật
                // không rơi về màu mặc định khi tên ca không chứa "Sáng/Chiều/Đêm".
                sacThai: shiftObj.sacThai || 'morning',
                ngayLamViec: dateStr,
                avatarColor: existing ? existing.avatarColor : '#1e3a8a',
                trangThai: 'DA_PHAN',
                coTangCa: !!shiftObj.coTangCa,
                gioTangCaDuKien: shiftObj.gioTangCaDuKien || 0,
                ghiChuOt: shiftObj.ghiChuOt || '',
                hasActiveContract: true
            };
            if (idx >= 0) list[idx] = entry;
            else list.push(entry);
        } else if (idx >= 0) {
            list.splice(idx, 1);
        }

        if (typeof window.phancaRefreshCalendarForDate === 'function') {
            window.phancaRefreshCalendarForDate(dateStr);
        }
    }

    function toggleRosterShiftAccordion(maCa) {
        const card = document.getElementById('rosterShiftCard_' + maCa);
        if (!card) return;
        card.classList.toggle('is-collapsed');
        updateToggleAllRosterButtonText();
    }

    function toggleAllRosterAccordions() {
        const cards = document.querySelectorAll('.roster-shift-card');
        if (!cards || cards.length === 0) return;
        const hasOpen = Array.from(cards).some(c => !c.classList.contains('is-collapsed'));
        cards.forEach(c => {
            if (hasOpen) c.classList.add('is-collapsed');
            else c.classList.remove('is-collapsed');
        });
        updateToggleAllRosterButtonText();
    }

    function updateToggleAllRosterButtonText() {
        const btn = document.getElementById('btnToggleAllRoster');
        if (!btn) return;
        const cards = document.querySelectorAll('.roster-shift-card');
        if (!cards || cards.length === 0) return;
        const hasOpen = Array.from(cards).some(c => !c.classList.contains('is-collapsed'));
        btn.innerHTML = hasOpen
            ? '<i class="bi bi-arrows-collapse me-1"></i>Thu gọn tất cả'
            : '<i class="bi bi-arrows-expand me-1"></i>Mở tất cả';
    }

    function renderModalDayRoster(chosenDate) {
        const container = document.getElementById('modalDayRosterContent');
        const badge = document.getElementById('modalDayRosterTotalBadge');
        if (!container) return;

        if (!chosenDate) {
            if (badge) badge.textContent = '0 người trực';
            container.innerHTML = '<div class="text-center py-2 text-muted small"><i class="bi bi-calendar-x me-1"></i>Chưa chọn ngày nào trên lịch.</div>';
            return;
        }

        const shiftsOnDate = getModalMonthShifts(chosenDate);
        if (badge) badge.textContent = shiftsOnDate.length + ' người trực';

        // Lấy danh sách ca từ caList (hoặc mặc định 3 ca xoay chuẩn 24/7: Ca Sáng, Ca Chiều, Ca Đêm)
        const allCaList = (window.phancaCalendarData && window.phancaCalendarData.caList && window.phancaCalendarData.caList.length > 0)
            ? window.phancaCalendarData.caList
            : [
                { maCa: 1, tenCa: 'Ca Sáng (06:00 - 14:00)', gio: '06:00 - 14:00', sacThai: 'morning', quaDem: false },
                { maCa: 2, tenCa: 'Ca Chiều (14:00 - 22:00)', gio: '14:00 - 22:00', sacThai: 'afternoon', quaDem: false },
                { maCa: 3, tenCa: 'Ca Đêm (22:00 - 06:00)', gio: '22:00 - 06:00', sacThai: 'night', quaDem: true }
            ];

        // Ưu tiên 3 ca xoay chuẩn 24/7 của khách sạn (Ca Sáng, Ca Chiều, Ca Đêm); ca khác chỉ hiện khi có người trực
        const displayCaList = allCaList.filter(ca => ca.sacThai !== 'office' || shiftsOnDate.some(s => s.maCa === ca.maCa));

        // Lấy mã ca hiện đang được chọn trên thanh cấu hình để ưu tiên mở sẵn
        const selectedRadio = document.querySelector('input[name="MaCa"]:checked');
        const currentActiveMaCa = selectedRadio ? parseInt(selectedRadio.value) : 0;

        let html = '';
        displayCaList.forEach(ca => {
            const caShifts = shiftsOnDate.filter(s => s.maCa === ca.maCa);
            const badgeClass = getShiftBadgeClassByKind(ca.sacThai);
            const iconClass = getShiftIconClassByKind(ca.sacThai);
            // Mặc định luôn thu gọn các thẻ ca theo yêu cầu người dùng
            const collapsedClass = 'is-collapsed';

            html += `
                <div class="roster-shift-card ${collapsedClass}" id="rosterShiftCard_${ca.maCa}">
                    <div class="roster-shift-header" onclick="toggleRosterShiftAccordion(${ca.maCa})">
                        <div class="d-flex align-items-center gap-2">
                            <span class="badge ${badgeClass} rounded-pill px-2 py-0.5" style="font-size: 0.68rem;">
                                <i class="bi ${iconClass} me-1"></i>${shortShiftName(ca.tenCa)}
                            </span>
                            <span class="text-muted small font-monospace">${ca.gio || ''}</span>
                            ${ca.quaDem ? '<span class="badge bg-warning text-dark border border-warning" style="font-size: 0.62rem;">+30% đêm</span>' : ''}
                        </div>
                        <div class="d-flex align-items-center gap-2">
                            <span class="badge ${caShifts.length > 0 ? 'bg-secondary-subtle text-secondary border' : 'bg-light text-muted border'}" style="font-size: 0.68rem;">
                                ${caShifts.length} nhân sự
                            </span>
                            <i class="bi bi-chevron-down roster-chevron"></i>
                        </div>
                    </div>
                    <div class="roster-shift-body" id="rosterShiftBody_${ca.maCa}">
            `;

            if (caShifts.length === 0) {
                html += `
                    <div class="text-muted text-center py-2 small fst-italic">
                        <i class="bi bi-dash-circle me-1"></i>Chưa có nhân sự trực ca này.
                    </div>
                `;
            } else {
                html += '<div class="d-flex flex-column gap-1">';
                caShifts.forEach(s => {
                    const hasOt = (s.coTangCa || (parseFloat(s.gioTangCaDuKien) > 0));
                    const otHours = parseFloat(s.gioTangCaDuKien || 0);
                    html += `
                        <div class="roster-emp-item p-1.5 px-2 rounded-2 border d-flex align-items-center justify-content-between bg-white" style="font-size: 0.76rem;">
                            <div class="d-flex align-items-center gap-1.5 overflow-hidden">
                                <span class="roster-avatar-dot" style="background-color: ${s.avatarColor || '#1e3a8a'};"></span>
                                <strong class="text-dark text-truncate">${s.hoTen}</strong>
                                <span class="text-muted small">(${s.maNhanVienHienThi || s.tenPhongBan || ''})</span>
                            </div>
                            <div class="d-flex align-items-center gap-1 flex-shrink-0">
                                ${hasOt ? `
                                    <span class="badge bg-danger text-white border border-danger fw-bold" style="font-size: 0.72rem;" title="${s.ghiChuOt || 'Tăng ca'}">
                                        <i class="bi bi-clock-history me-1"></i>+${otHours.toFixed(1)}h OT
                                    </span>` : ''}
                            </div>
                        </div>
                    `;
                });
                html += '</div>';
            }

            html += `
                    </div>
                </div>
            `;
        });

        container.innerHTML = html;
        updateToggleAllRosterButtonText();
    }

    function onModalDateChanged() {
        const dateInput = document.getElementById('inputNgayLamViecModal');
        const chosenDate = dateInput ? dateInput.value : '';

        let freeCount = 0;
        let busyCount = 0;
        const allEmpRows = document.querySelectorAll('.modal-emp-row');
        allEmpRows.forEach(row => {
            const empId = parseInt(row.getAttribute('data-emp-id'));
            const statusEl = document.getElementById('shiftStatus-' + empId);

            const existingShift = chosenDate ? findModalEmpShift(empId, chosenDate) : null;
            if (existingShift) {
                busyCount++;
                if (statusEl) statusEl.innerHTML = '<span class="badge bg-warning-subtle text-warning-emphasis border py-0.5 px-1.5" style="font-size: 0.68rem;" title="' + existingShift.tenCa + '">'
                    + '<i class="bi bi-clock-fill me-1"></i>' + shortShiftName(existingShift.tenCa)
                    + ' (' + existingShift.gioBatDau + '-' + existingShift.gioKetThuc + ')</span>';
            } else {
                freeCount++;
                if (statusEl) statusEl.innerHTML = '<span class="badge bg-light text-muted border py-0.5 px-1.5" style="font-size: 0.68rem;"><i class="bi bi-dash-circle me-1"></i>Trống ca</span>';
            }
        });

        const cntAll = document.getElementById('countFilterAll');
        const cntFree = document.getElementById('countFilterFree');
        const cntBusy = document.getElementById('countFilterBusy');
        if (cntAll) cntAll.textContent = allEmpRows.length;
        if (cntFree) cntFree.textContent = freeCount;
        if (cntBusy) cntBusy.textContent = busyCount;

        renderModalDayRoster(chosenDate);
        filterModalEmployees();
    }

    function filterModalEmployees() {
        const kw = (document.getElementById('modalEmpSearchInput')?.value || '').trim().toLowerCase();
        const dept = document.getElementById('modalDeptFilter')?.value || '';
        const chosenDate = document.getElementById('inputNgayLamViecModal')?.value || '';
        let visibleCount = 0;

        document.querySelectorAll('.modal-emp-row').forEach(row => {
            const name = row.getAttribute('data-emp-name') || '';
            const code = row.getAttribute('data-emp-code') || '';
            const rowDept = row.getAttribute('data-dept-id') || '';
            const empId = parseInt(row.getAttribute('data-emp-id'));

            const matchKw = !kw || name.includes(kw) || code.includes(kw);
            const matchDept = !dept || rowDept === dept;

            let matchStatus = true;
            if (chosenDate && currentModalShiftFilter !== 'all') {
                const hasShift = !!findModalEmpShift(empId, chosenDate);
                if (currentModalShiftFilter === 'free' && hasShift) matchStatus = false;
                if (currentModalShiftFilter === 'busy' && !hasShift) matchStatus = false;
            }

            if (matchKw && matchDept && matchStatus) {
                row.classList.remove('d-none');
                visibleCount++;
            } else {
                row.classList.add('d-none');
            }
        });

        const emptyAlert = document.getElementById('modalEmpEmptyFilterRow');
        if (emptyAlert) {
            emptyAlert.classList.toggle('d-none', visibleCount > 0);
        }
    }

    function selectAllModalEmployees(checked) {
        document.querySelectorAll('.modal-emp-row:not(.d-none) .modal-emp-chk').forEach(chk => {
            chk.checked = checked;
        });
        updateModalSelectedCount();
    }

    function toggleModalMasterCheckbox(master) {
        selectAllModalEmployees(master.checked);
    }

    function setModalOtHours(hours) {
        const el = document.getElementById('modalGioTangCa');
        if (el) {
            el.value = Number(hours).toFixed(1);
            syncOtPresetButtons(hours);
            updateModalSelectedCount();
        }
    }

    function syncOtPresetButtons(hours) {
        const val = parseFloat(hours) || 0;
        const buttons = document.querySelectorAll('.btn-modal-ot-preset');
        buttons.forEach(btn => {
            const btnHours = parseFloat(btn.getAttribute('data-ot-hours')) || 0;
            if (Math.abs(btnHours - val) < 0.05) {
                btn.classList.add('active', 'btn-danger', 'text-white');
                btn.classList.remove('btn-outline-danger');
            } else {
                btn.classList.remove('active', 'btn-danger', 'text-white');
                btn.classList.add('btn-outline-danger');
            }
        });
    }

    function updateModalSelectedCount() {
        const count = document.querySelectorAll('.modal-emp-chk:checked').length;
        const submitLabel = document.getElementById('submitCountLabel');
        if (submitLabel) submitLabel.textContent = count;

        // Tóm tắt ngay trên thanh cấu hình (thay cho badge rời rạc trước đây)
        const summary = document.getElementById('modalSchedulingSummaryBadge');
        if (summary) {
            const soNgay = modalSelectedDates.size;
            const otEl = document.getElementById('modalGioTangCa');
            const otVal = otEl ? parseFloat(otEl.value) : 0;
            const otBadge = (otVal > 0) ? ` (+${otVal.toFixed(1)}h OT)` : '';
            if (count === 0) {
                summary.innerHTML = '<i class="bi bi-check2-all"></i> Chưa chọn nhân sự';
            } else {
                summary.innerHTML = '<i class="bi bi-check2-all"></i> ' + count + ' nhân sự × ' + soNgay + ' ngày' + otBadge;
            }
        }
    }

    function validatePhanCaSubmit(e) {
        const huy = () => {
            if (e) {
                e.preventDefault();
                e.stopPropagation();
            }
        };

        if (modalSelectedDates.size === 0) {
            huy();
            showQuickToast('⚠️ Vui lòng chọn ít nhất một ngày làm việc trên lịch trước khi lưu phân ca.');
            return false;
        }
        if (document.querySelectorAll('.modal-emp-chk:checked').length === 0) {
            huy();
            showQuickToast('⚠️ Vui lòng chọn ít nhất một nhân viên trong danh sách trước khi lưu phân ca.');
            return false;
        }

        const otEl = document.getElementById('modalGioTangCa');
        const otVal = otEl ? parseFloat(otEl.value) : 0;
        if (isNaN(otVal) || otVal < 0 || otVal > 4.0) {
            huy();
            showQuickToast('⚠️ Số giờ tăng ca (OT) phải từ 0.0 đến 4.0 giờ/ngày theo Điều 107 Bộ luật Lao động 2019.');
            return false;
        }

        return true;
    }

    // =========================================================================
    // 👥 POPUP XEM TOÀN BỘ NHÂN SỰ ĐI LÀM TRONG NGÀY (DAY ROSTER MODAL)
    // =========================================================================
    let currentRosterDate = '';

    function openDayRosterModal(dateStr, dateLabel) {
        currentRosterDate = dateStr;
        const titleEl = document.getElementById('modalDayRosterTitle');
        const subEl = document.getElementById('modalDayRosterSubtitle');
        const shiftsListEl = document.getElementById('dayRosterShiftsList');
        const totalSummaryEl = document.getElementById('dayRosterTotalSummary');

        if (titleEl) titleEl.textContent = 'Nhân Sự Trực ' + (dateLabel || dateStr);
        if (subEl) subEl.textContent = 'Ngày làm việc: ' + dateStr + ' · Trích xuất từ lịch phân ca 24/7';

        const dayShifts = WEEK_SHIFTS_DATA.filter(s => s.date === dateStr);

        // Đếm theo MaCa thay vì dò tên ca. Trước đây ca nào không chứa
        // "sáng"/"chiều"/"đêm" đều bị cộng nhầm vào ô Ca Sáng.
        document.querySelectorAll('.day-roster-stat').forEach(el => {
            const maCa = Number(el.getAttribute('data-ca-id'));
            const count = dayShifts.filter(s => Number(s.maCa) === maCa).length;
            const valueEl = el.querySelector('.fw-bold');
            if (valueEl) valueEl.textContent = count + ' NV';
        });

        if (totalSummaryEl) totalSummaryEl.innerHTML = `<i class="bi bi-info-circle text-primary me-1"></i>Tổng cộng: <strong>${dayShifts.length}</strong> ca trực được phân bổ cho ngày này.`;

        if (shiftsListEl) {
            if (dayShifts.length === 0) {
                shiftsListEl.innerHTML = `
                    <div class="text-center py-5 bg-white rounded-4 border shadow-sm">
                        <i class="bi bi-calendar-x fs-1 text-warning d-block mb-2"></i>
                        <h6 class="fw-bold text-dark">Chưa có nhân viên nào được phân ca trong ngày này</h6>
                        <p class="text-muted small mb-3">Ngày ${dateStr} hiện tại hoàn toàn trống lịch trực.</p>
                        <button type="button" class="btn btn-sm btn-primary rounded-pill px-4 fw-semibold" onclick="openCreateShiftForDate()">
                            <i class="bi bi-plus-circle me-1"></i> Phân ca ngay cho ngày này
                        </button>
                    </div>
                `;
            } else {
                const groups = {};
                dayShifts.forEach(s => {
                    // Gom theo MaCa, không theo tên ca: hai ca khác nhau có thể
                    // trùng tên (người dùng đặt tự do), gộp theo tên sẽ trộn lẫn
                    // hai khung giờ vào cùng một thẻ và cộng dồn sai số nhân sự.
                    if (!groups[s.maCa]) {
                        groups[s.maCa] = {
                            maCa: s.maCa,
                            tenCa: s.tenCa,
                            time: s.time,
                            sacThai: s.sacThai,
                            items: []
                        };
                    }
                    groups[s.maCa].items.push(s);
                });

                let html = '';
                Object.values(groups).forEach(g => {
                    // Màu badge/icon lấy từ sacThai do máy chủ tính sẵn, không dò
                    // lại tên ca — tên ca là dữ liệu người dùng sửa được.
                    const kind = g.sacThai;
                    const badgeClass = getShiftBadgeClassByKind(kind);
                    const iconClass = getShiftIconClassByKind(kind);
                    const headBg = kind === 'night' ? 'background:#0f172a;' : (kind === 'afternoon' ? 'background:#fffbeb;' : 'background:#eff6ff;');
                    html += `
                        <div class="card border-0 rounded-4 shadow-sm overflow-hidden bg-white">
                            <div class="card-header py-2 px-3 border-bottom d-flex align-items-center justify-content-between" style="${headBg}">
                                <div class="d-flex align-items-center gap-2">
                                    <span class="badge ${badgeClass} rounded-pill px-3 py-1 fw-bold">
                                        <i class="bi ${iconClass} me-1"></i>${g.tenCa}
                                    </span>
                                    <span class="font-monospace small fw-bold">${g.time}</span>
                                </div>
                                <span class="badge ${badgeClass} rounded-pill">${g.items.length} nhân sự</span>
                            </div>
                            <div class="card-body p-0">
                                <div class="table-responsive">
                                    <table class="table table-hover align-middle mb-0" style="font-size: 0.82rem;">
                                        <thead class="table-light">
                                            <tr>
                                                <th class="ps-3" style="width: 40px;">#</th>
                                                <th>Họ & Tên</th>
                                                <th>Mã NV</th>
                                                <th>Phòng Ban</th>
                                                <th>Chức Vụ</th>
                                                <th class="text-end pe-3">Trạng Thái</th>
                                            </tr>
                                        </thead>
                                        <tbody>
                    `;

                    g.items.forEach((item, idx) => {
                        html += `
                            <tr>
                                <td class="ps-3 text-muted fw-semibold">${idx + 1}</td>
                                <td>
                                    <div class="d-flex align-items-center gap-2">
                                        <div class="rounded-circle bg-primary bg-opacity-10 text-primary fw-bold d-flex align-items-center justify-content-center" style="width: 28px; height: 28px; font-size: 0.75rem;">
                                            ${(item.empName ? item.empName.charAt(0) : 'N')}
                                        </div>
                                        <strong class="text-dark">${item.empName || ('NV #' + item.empId)}</strong>
                                    </div>
                                </td>
                                <td><span class="badge bg-light text-dark border font-monospace">${item.empCode || ('#' + item.empId)}</span></td>
                                <td><span class="text-secondary">${item.deptName || '—'}</span></td>
                                <td><span class="text-muted">${item.chucVu || '—'}</span></td>
                                <td class="text-end pe-3">
                                    ${item.hasEvent ? `<button type="button" class="badge shift-event-badge rounded-pill px-2 py-1 me-1 fw-bold" onclick="openMatrixEventDetailModal(${item.maPhanCa}, '${escapeDinhBienHtml(item.empName || '').replace(/'/g, "\\'")}')"><i class="bi bi-stars me-1"></i>${escapeDinhBienHtml(item.eventBadge || 'Trực SK')}</button>` : ''}
                                    <span class="badge bg-success-subtle text-success border rounded-pill">
                                        <i class="bi bi-check-circle me-1"></i>Đã phân ca
                                    </span>
                                </td>
                            </tr>
                        `;
                    });

                    html += `
                                        </tbody>
                                    </table>
                                </div>
                            </div>
                        </div>
                    `;
                });

                shiftsListEl.innerHTML = html;
            }
        }

        const modalEl = document.getElementById('modalDayRoster');
        if (modalEl) {
            const modal = new bootstrap.Modal(modalEl);
            modal.show();
        }
    }

    function openCreateShiftForDate() {
        const rosterModalEl = document.getElementById('modalDayRoster');
        if (rosterModalEl) {
            const rosterModal = bootstrap.Modal.getInstance(rosterModalEl);
            if (rosterModal) rosterModal.hide();
        }

        if (currentRosterDate) {
            selectModalDateSingle(currentRosterDate);
        }

        const createModalEl = document.getElementById('modalCreatePhanCa');
        if (createModalEl) {
            const createModal = new bootstrap.Modal(createModalEl);
            createModal.show();
        }
    }

    // Mở modal xếp ca nhanh khi click vào ô trống trong Ma trận
    function openQuickAssignModal(maNhanVien, dateStr, maCa) {
        selectModalDateSingle(dateStr);

        if (maCa) {
            selectModalShift(maCa);
        }

        document.querySelectorAll('.modal-emp-chk').forEach(chk => chk.checked = false);
        if (maNhanVien) {
            const targetChk = document.querySelector('.modal-emp-chk[value="' + maNhanVien + '"]');
            if (targetChk) targetChk.checked = true;
        }

        updateModalSelectedCount();

        const modal = bootstrap.Modal.getInstance(document.getElementById('modalCreatePhanCa'))
            || new bootstrap.Modal(document.getElementById('modalCreatePhanCa'));
        modal.show();
    }

    // Mở modal lập lịch chi tiết để phân ca đáp ứng Nhu cầu sự kiện
    function openCreateShiftForEventDemand(deptId, dateStr, roleName, eventTitle, deptName) {
        if (!dateStr) {
            dateStr = TODAY_STR;
        }

        if (dateStr < TODAY_STR) {
            showQuickToast('⚠️ Sự kiện đã diễn ra trong quá khứ (' + dateStr + '). Vui lòng chọn ngày hiện tại hoặc tương lai để xếp ca.');
            return;
        }

        // 1. Chuyển tháng bộ lịch modal nếu sự kiện nằm ở tháng khác
        const parts = dateStr.split('-');
        if (parts.length === 3) {
            const yr = parseInt(parts[0], 10);
            const mo = parseInt(parts[1], 10);
            if (!isNaN(yr) && !isNaN(mo) && (yr !== modalCalYear || mo !== modalCalMonth)) {
                modalCalYear = yr;
                modalCalMonth = mo;
                renderModalCalendar();
            }
        }

        // 2. Chọn ngày sự kiện
        selectModalDateSingle(dateStr);

        // 3. Lọc theo phòng ban tương ứng
        const deptSelect = document.getElementById('modalDeptFilter');
        if (deptSelect) {
            deptSelect.value = deptId ? deptId.toString() : '';
        }

        // 4. Lọc nhân sự chưa có ca để ưu tiên hiển thị nhân sự sẵn sàng
        filterModalEmpByShiftStatus('free');

        // 5. Gợi ý lý do/công việc trong ghi chú OT nếu có
        const ghiChuOt = document.getElementById('modalGhiChuOt');
        if (ghiChuOt && eventTitle) {
            ghiChuOt.value = 'Sự kiện: ' + eventTitle + (roleName ? (' - ' + roleName) : '');
        }

        // 6. Mở modal phân ca
        const modalEl = document.getElementById('modalCreatePhanCa');
        if (modalEl) {
            const modal = bootstrap.Modal.getInstance(modalEl) || new bootstrap.Modal(modalEl);
            modal.show();
        }

        const msg = '✨ Đã mở lưới phân ca ngày ' + dateStr + (deptName ? (' cho ' + deptName) : '') + (eventTitle ? (' phục vụ sự kiện "' + eventTitle + '"') : '');
        showQuickToast(msg);
    }
    window.openCreateShiftForEventDemand = openCreateShiftForEventDemand;

