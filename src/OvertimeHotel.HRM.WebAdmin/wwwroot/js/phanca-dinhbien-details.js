    /* =========================================================================
       CẤU HÌNH ĐỊNH BIÊN CA (PRD 3.5)
       Hai chế độ trên cùng một lưới:
         * "nen"  — mức chung mọi ngày, ghi vào dinh_bien_ca
         * "ngay" — mức riêng của ngày đang xem, ghi vào dinh_bien_ngay
       Lưới chỉ hiển thị một chế độ tại một thời điểm, và chỉ những ô người dùng
       thực sự sửa mới được gửi lên — nếu gửi cả lưới ở chế độ "ngay" thì mọi ô
       kế thừa từ mức nền sẽ bị biến thành dòng đè, làm mất tính "chỉ ghi phần lệch".
       ========================================================================= */
    let dinhBienMode = 'nen';
    let currentDinhBienDate = _phancaCfg.currentDinhBienDate || '';
    let activeDinhBienDeptId = 'all';
    let onlyConfiguredNorms = false;

    function dinhBienOriginalValue(input) {
        // Ở chế độ ngày, ô chưa có dòng riêng hiển thị số của mức nền — đó là giá
        // trị gốc để so sánh, không phải 0.
        const mucNen = parseInt(input.dataset.mucNen || '0', 10);
        const mucNgay = parseInt(input.dataset.mucNgay || '0', 10);
        return dinhBienMode === 'nen' ? mucNen : (mucNgay > 0 ? mucNgay : mucNen);
    }

    function getDinhBienCellEffectiveValue(cell) {
        const input = cell.querySelector('.dinh-bien-input');
        if (input) {
            const parsed = parseInt(input.value || '0', 10);
            return Number.isFinite(parsed) && parsed > 0 ? parsed : 0;
        }
        const mucNen = parseInt(cell.dataset.mucNen || '0', 10);
        const mucNgay = parseInt(cell.dataset.mucNgay || '0', 10);
        return dinhBienMode === 'nen' ? mucNen : (mucNgay > 0 ? mucNgay : mucNen);
    }

    function updateDinhBienCellVisual(cell, val) {
        const mucNen = parseInt(cell.dataset.mucNen || '0', 10);
        const hienCo = parseInt(cell.dataset.hienCo || '0', 10);
        const input = cell.querySelector('.dinh-bien-input');
        const badge = cell.querySelector('.dinh-bien-day-badge');
        const isDayOverride = dinhBienMode === 'ngay' && val > 0 && val !== mucNen;

        if (input) {
            input.classList.toggle('has-day-override', isDayOverride);
        }
        if (badge) {
            badge.classList.toggle('d-none', !isDayOverride);
            if (isDayOverride) {
                badge.textContent = mucNen > 0 ? ('riêng · chuẩn ' + mucNen) : 'riêng';
                badge.title = mucNen > 0
                    ? ('Định biên riêng theo ngày (Mức chuẩn: ' + mucNen + ')')
                    : 'Định biên riêng theo ngày';
            }
        }

        const countSpan = cell.querySelector('.dinh-bien-hien-co');
        if (countSpan) {
            if (val > 0 && hienCo >= val) {
                countSpan.className = 'badge rounded-pill px-1.5 py-0.5 bg-success-subtle text-success border border-success-subtle dinh-bien-hien-co d-inline-flex align-items-center gap-0.5';
                countSpan.innerHTML = '<i class="bi bi-check-circle-fill"></i> Đủ (' + hienCo + '/' + val + ')';
                countSpan.title = 'Đã đủ định biên (' + hienCo + '/' + val + ')';
            } else if (val > 0 && hienCo < val) {
                countSpan.className = 'badge rounded-pill px-1.5 py-0.5 bg-danger-subtle text-danger border border-danger-subtle dinh-bien-hien-co d-inline-flex align-items-center gap-0.5';
                countSpan.innerHTML = '<i class="bi bi-exclamation-triangle-fill"></i> Thiếu ' + (val - hienCo) + ' (' + hienCo + '/' + val + ')';
                countSpan.title = 'Thiếu ' + (val - hienCo) + ' người (hiện có ' + hienCo + '/' + val + ')';
            } else {
                countSpan.className = 'badge rounded-pill px-1.5 py-0.5 bg-light text-muted border dinh-bien-hien-co';
                countSpan.textContent = 'Có ' + hienCo;
                countSpan.title = 'Chưa đặt định biên · Hiện có ' + hienCo + ' người trực';
            }
        }
    }

    function updateDinhBienRowCapacity(row) {
        if (!row) return;
        const quanSo = parseInt(row.dataset.quanSo || '0', 10);
        let rowTotal = 0;
        const cells = row.querySelectorAll('.dinh-bien-cell');
        cells.forEach(function (cell) {
            rowTotal += getDinhBienCellEffectiveValue(cell);
        });

        const isOver = rowTotal > 0 && rowTotal > quanSo;
        cells.forEach(function (cell) {
            const input = cell.querySelector('.dinh-bien-input');
            if (!input) return;
            const v = getDinhBienCellEffectiveValue(cell);
            input.classList.toggle('is-over-capacity', isOver && v > 0);
        });

        const totalBadge = row.querySelector('.dinh-bien-row-total-badge');
        if (totalBadge) {
            if (rowTotal <= 0) {
                totalBadge.className = 'badge rounded-pill px-2 py-0.5 dinh-bien-row-total-badge d-none';
            } else if (isOver) {
                totalBadge.className = 'badge rounded-pill px-2 py-0.5 dinh-bien-row-total-badge bg-danger-subtle text-danger border border-danger-subtle';
                totalBadge.textContent = 'Định mức/ngày: ' + rowTotal + '/' + quanSo + ' · Vượt quân số';
                totalBadge.title = 'Tổng định biên cả ngày (' + rowTotal + ') vượt quá quân số khả dụng (' + quanSo + ' NV)';
            } else {
                totalBadge.className = 'badge rounded-pill px-2 py-0.5 dinh-bien-row-total-badge bg-primary-subtle text-primary border border-primary-subtle';
                totalBadge.textContent = 'Định mức/ngày: ' + rowTotal + '/' + quanSo;
                totalBadge.title = 'Tổng định biên 3 ca trong ngày (' + rowTotal + ') / quân số khả dụng (' + quanSo + ' NV)';
            }
        }
    }

    function updateDinhBienSummaryStrip() {
        const form = document.getElementById('formDinhBien');
        const dateStr = form ? form.dataset.ngay : currentDinhBienDate;
        const shortDate = dateStr ? dateStr.split('-').slice(1).reverse().join('/') : '';

        let visibleRows = 0;
        const visibleDepts = new Set();
        let totalCells = 0;
        let configuredCells = 0;
        let overrideCells = 0;
        let totalQuota = 0;
        let totalScheduled = 0;
        let totalShortage = 0;
        let shortageSlots = 0;

        document.querySelectorAll('#tableDinhBienMatrix tr.dinh-bien-row').forEach(function (row) {
            if (row.style.display === 'none') return;
            visibleRows++;
            visibleDepts.add(row.dataset.deptId || '');
            row.querySelectorAll('.dinh-bien-cell').forEach(function (cell) {
                totalCells++;
                const mucNen = parseInt(cell.dataset.mucNen || '0', 10);
                const hienCo = parseInt(cell.dataset.hienCo || '0', 10);
                const val = getDinhBienCellEffectiveValue(cell);
                totalScheduled += hienCo;
                if (val > 0) {
                    configuredCells++;
                    totalQuota += val;
                    if (dinhBienMode === 'ngay' && val !== mucNen) overrideCells++;
                    if (hienCo < val) {
                        shortageSlots++;
                        totalShortage += (val - hienCo);
                    }
                }
            });
        });

        const elPos = document.getElementById('dbKpiPositions');
        const elDepts = document.getElementById('dbKpiDepts');
        const elCfg = document.getElementById('dbKpiConfigured');
        const elCfgSub = document.getElementById('dbKpiConfiguredSub');
        const elQuota = document.getElementById('dbKpiTotalQuota');
        const elSched = document.getElementById('dbKpiTotalScheduled');
        const elDateLbl = document.getElementById('dbKpiDateLabel');
        const elShort = document.getElementById('dbKpiShortage');
        const elShortSub = document.getElementById('dbKpiShortageSub');
        const elCard = document.getElementById('dbKpiStatusCard');

        if (elPos) elPos.textContent = visibleRows + ' vị trí';
        if (elDepts) {
            elDepts.textContent = activeDinhBienDeptId === 'all'
                ? (visibleDepts.size + ' bộ phận xoay ca 24/7')
                : 'Đang lọc theo 1 bộ phận';
        }
        if (elCfg) elCfg.textContent = configuredCells + ' / ' + totalCells + ' ô';
        if (elCfgSub) {
            elCfgSub.textContent = dinhBienMode === 'ngay'
                ? (overrideCells > 0 ? (overrideCells + ' ô điều chỉnh riêng ngày ' + shortDate) : ('Chưa có ô riêng ngày ' + shortDate))
                : 'Mức chuẩn áp dụng mọi ngày';
        }
        if (elQuota) elQuota.textContent = totalQuota + ' lượt';
        if (elSched) elSched.textContent = 'Đã xếp ' + totalScheduled + ' lượt ngày ' + shortDate;
        if (elDateLbl) elDateLbl.textContent = shortDate;

        if (elCard && elShort && elShortSub) {
            elCard.classList.remove('is-danger', 'is-ok');
            if (configuredCells === 0) {
                elShort.textContent = 'Chưa đặt mức';
                elShortSub.textContent = 'Nhập số người tối thiểu vào các ô ca';
            } else if (totalShortage > 0) {
                elCard.classList.add('is-danger');
                elShort.textContent = 'Thiếu ' + totalShortage + ' người';
                elShortSub.textContent = shortageSlots + ' ô ca chưa đạt định biên';
            } else {
                elCard.classList.add('is-ok');
                elShort.textContent = 'Đủ 100%';
                elShortSub.textContent = 'Đáp ứng đủ ' + configuredCells + ' ô đã cấu hình';
            }
        }
    }

    function applyDinhBienRowVisibility() {
        const visibleByDept = new Map();
        document.querySelectorAll('#tableDinhBienMatrix tr.dinh-bien-row').forEach(function (row) {
            const deptId = row.dataset.deptId || '';
            const matchDept = activeDinhBienDeptId === 'all' || deptId === activeDinhBienDeptId;
            let matchConfigured = true;
            if (onlyConfiguredNorms) {
                matchConfigured = false;
                row.querySelectorAll('.dinh-bien-cell').forEach(function (cell) {
                    if (getDinhBienCellEffectiveValue(cell) > 0) matchConfigured = true;
                });
            }
            const show = matchDept && matchConfigured;
            row.style.display = show ? '' : 'none';
            if (show) {
                visibleByDept.set(deptId, (visibleByDept.get(deptId) || 0) + 1);
            }
        });

        document.querySelectorAll('#tableDinhBienMatrix tr.dinh-bien-dept-header-row').forEach(function (hdr) {
            const deptId = hdr.dataset.deptId || '';
            hdr.style.display = (visibleByDept.get(deptId) || 0) > 0 ? '' : 'none';
        });

        updateDinhBienSummaryStrip();
    }

    function toggleDinhBienConfiguredOnly(checked) {
        onlyConfiguredNorms = !!checked;
        applyDinhBienRowVisibility();
        renderDayDemandAlerts();
    }

    function updateDinhBienCellBadge(input) {
        if (!input) return;
        const cell = input.closest('.dinh-bien-cell');
        const row = input.closest('.dinh-bien-row');
        const val = parseInt(input.value || '0', 10) || 0;
        if (cell) updateDinhBienCellVisual(cell, val);
        if (row) updateDinhBienRowCapacity(row);
        updateDinhBienSummaryStrip();
        updateDinhBienFooter();
        renderDayDemandAlerts();
    }

    function renderDinhBienGrid() {
        document.querySelectorAll('.dinh-bien-cell').forEach(function (cell) {
            const input = cell.querySelector('.dinh-bien-input');
            const numSpan = cell.querySelector('.dinh-bien-display-num');
            const mucNen = parseInt(cell.dataset.mucNen || '0', 10);
            const mucNgay = parseInt(cell.dataset.mucNgay || '0', 10);

            const val = dinhBienMode === 'nen' ? mucNen : (mucNgay > 0 ? mucNgay : mucNen);

            if (input) {
                input.value = val > 0 ? val : '';
            }
            if (numSpan) {
                numSpan.textContent = val > 0 ? val : '—';
            }

            updateDinhBienCellVisual(cell, val);
        });

        document.querySelectorAll('#tableDinhBienMatrix tr.dinh-bien-row').forEach(updateDinhBienRowCapacity);
        applyDinhBienRowVisibility();
        updateDinhBienFooter();
        renderDayDemandAlerts();
    }

    let currentDayEvents = null;

    function escapeDinhBienHtml(str) {
        return String(str ?? '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function getCurrentDayEvents() {
        if (Array.isArray(currentDayEvents)) return currentDayEvents;
        const form = document.getElementById('formDinhBien');
        if (form && form.dataset.initialEvents) {
            try {
                currentDayEvents = JSON.parse(form.dataset.initialEvents) || [];
                return currentDayEvents;
            } catch { /* ignore */ }
        }
        return [];
    }

    function renderDayDemandAlerts() {
        const container = document.getElementById('dinhBienDayAlertsContainer');
        if (!container) return;

        if (dinhBienMode !== 'ngay') {
            container.classList.add('d-none');
            container.innerHTML = '';
            return;
        }

        const form = document.getElementById('formDinhBien');
        const dateStr = form ? form.dataset.ngay : currentDinhBienDate;
        const formattedDate = dateStr ? dateStr.split('-').reverse().join('/') : '';
        const dayEvents = getCurrentDayEvents();

        const neededPositions = [];
        let totalShortage = 0;

        document.querySelectorAll('.dinh-bien-cell').forEach(function (cell) {
            const row = cell.closest('.dinh-bien-row');
            if (row && activeDinhBienDeptId !== 'all' && row.dataset.deptId !== activeDinhBienDeptId) {
                return;
            }
            const tenCa = cell.dataset.tenCa || 'Ca trực';
            const tenChucVu = cell.dataset.tenChucVu || '';
            const tenPhongBan = cell.dataset.tenPhongBan || '';
            const mucNen = parseInt(cell.dataset.mucNen || '0', 10);
            const hienCo = parseInt(cell.dataset.hienCo || '0', 10);
            const mucHienTai = getDinhBienCellEffectiveValue(cell);
            const mucNgay = dinhBienMode === 'ngay' && mucHienTai !== mucNen ? mucHienTai : parseInt(cell.dataset.mucNgay || '0', 10);

            const isBoosted = mucHienTai > 0 && mucHienTai > mucNen;
            const shortage = Math.max(0, mucHienTai - hienCo);

            if (shortage > 0 && mucHienTai > 0) {
                totalShortage += shortage;
                neededPositions.push({
                    tenCa: tenCa,
                    tenChucVu: tenChucVu,
                    tenPhongBan: tenPhongBan,
                    mucNen: mucNen,
                    mucNgay: mucNgay,
                    mucHienTai: mucHienTai,
                    hienCo: hienCo,
                    shortage: shortage,
                    isBoosted: isBoosted
                });
            }
        });

        container.classList.remove('d-none');

        let html = '';
        if (dayEvents.length > 0) {
            const totalEventNeed = dayEvents.reduce((sum, ev) => sum + (ev.tongNhuCau || 0), 0);
            const totalPulledFromShifts = dayEvents.reduce((sum, ev) => sum + (ev.dieuDongTuCaTruc || 0), 0);
            const totalEventShort = dayEvents.reduce((sum, ev) => sum + (ev.conThieuSuKien || 0), 0);
            html += '<div class="card border-0 rounded-3 shadow-xs overflow-hidden mb-2" style="border: 1px solid #c4b5fd !important; background: #faf5ff;">' +
                '<div class="card-header py-2 px-3 d-flex align-items-center justify-content-between" style="background: #f3e8ff; border-bottom: 1px solid #d8b4fe;">' +
                '<div class="d-flex align-items-center gap-2">' +
                '<div class="rounded-circle d-flex align-items-center justify-content-center" style="width: 28px; height: 28px; background: #7c3aed; color: white;">' +
                '<i class="bi bi-calendar-event-fill fs-6"></i>' +
                '</div>' +
                '<div>' +
                '<div class="fw-bold text-dark" style="font-size: 0.82rem;">' +
                'Ngày ' + formattedDate + ' có <span style="color: #6d28d9;" class="fw-bolder">' + dayEvents.length + ' sự kiện khách sạn</span> — cần cân nhắc tăng định biên ngày' +
                '</div>' +
                '<div class="text-muted" style="font-size: 0.7rem;">' +
                'Tổng nhu cầu sự kiện: <strong>' + totalEventNeed + ' người</strong> · Đã điều động từ ca trực: <strong>' + totalPulledFromShifts + ' người</strong>' +
                (totalEventShort > 0 ? ' · Sự kiện còn thiếu <strong class="text-danger">' + totalEventShort + ' người</strong>' : '') +
                '</div>' +
                '</div>' +
                '</div>' +
                '<span class="badge rounded-pill px-2.5 py-1" style="background: #7c3aed; color: #fff; font-size: 0.72rem;">' +
                '<i class="bi bi-stars me-1"></i>Ngày có sự kiện</span>' +
                '</div>' +
                '<div class="p-2.5 d-flex flex-column gap-1.5">';

            dayEvents.forEach(function (ev) {
                const guestsText = ev.soKhachDuKien > 0 ? ' · ' + ev.soKhachDuKien + ' khách' : '';
                const locText = ev.diaDiem ? ' · ' + escapeDinhBienHtml(ev.diaDiem) : '';
                const extraNeed = ev.conThieuSuKien > 0
                    ? '<span class="badge bg-danger-subtle text-danger border border-danger-subtle rounded-pill px-2 py-1" style="font-size: 0.7rem;">Thiếu ' + ev.conThieuSuKien + ' NV sự kiện</span>'
                    : '<span class="badge bg-success-subtle text-success border border-success-subtle rounded-pill px-2 py-1" style="font-size: 0.7rem;">Đã gán ' + (ev.daDieuDong || 0) + '/' + (ev.tongNhuCau || 0) + ' NV</span>';

                html += '<div class="d-flex flex-wrap align-items-center justify-content-between gap-2 p-2 rounded-2 bg-white border shadow-2xs">' +
                    '<div>' +
                    '<span class="fw-bold text-dark" style="font-size: 0.8rem;">' + escapeDinhBienHtml(ev.tenDuAn) + '</span>' +
                    '<div class="text-muted" style="font-size: 0.71rem;"><i class="bi bi-clock me-1"></i>' + escapeDinhBienHtml(ev.khungGio) + locText + guestsText + '</div>' +
                    '</div>' +
                    '<div class="d-flex align-items-center gap-1.5">' +
                    (ev.dieuDongTuCaTruc > 0 ? '<span class="badge bg-warning-subtle text-dark border border-warning-subtle rounded-pill px-2 py-1" style="font-size: 0.7rem;">Rút ' + ev.dieuDongTuCaTruc + ' người từ ca trực</span>' : '') +
                    extraNeed +
                    '</div>' +
                    '</div>';
            });

            html += '</div></div>';
        }

        if (neededPositions.length > 0) {
            html += '<div class="card border-0 rounded-3 shadow-xs overflow-hidden" style="border: 1px solid #fed7aa !important; background: #fffaf5;">' +
                '<div class="card-header py-2 px-3 d-flex align-items-center justify-content-between" style="background: #fff7ed; border-bottom: 1px solid #fed7aa;">' +
                '<div class="d-flex align-items-center gap-2">' +
                '<div class="rounded-circle d-flex align-items-center justify-content-center" style="width: 28px; height: 28px; background: #ea580c; color: white;">' +
                '<i class="bi bi-person-fill-exclamation fs-6"></i>' +
                '</div>' +
                '<div>' +
                '<div class="fw-bold text-dark" style="font-size: 0.82rem;">' +
                'Nhu cầu nhân sự ngày ' + formattedDate + ': <span class="text-danger fw-bolder">Cần bố trí thêm ' + totalShortage + ' người</span>' +
                '</div>' +
                '<div class="text-muted" style="font-size: 0.7rem;">' +
                'Có ' + neededPositions.length + ' vị trí ca trực chưa đủ số người tối thiểu theo định biên vận hành' +
                '</div>' +
                '</div>' +
                '</div>' +
                '<span class="badge bg-danger rounded-pill px-2.5 py-1" style="font-size: 0.72rem;">Thiếu ' + totalShortage + ' nhân sự</span>' +
                '</div>' +
                '<div class="p-2.5" style="max-height: 200px; overflow-y: auto;">' +
                '<div class="d-flex flex-column gap-1.5">';

            neededPositions.forEach(function (item) {
                const shiftBadge = item.tenCa.includes('Sáng')
                    ? '<span class="badge" style="background: #fef3c7; color: #92400e; border: 1px solid #fde68a; font-size: 0.68rem;">☀️ ' + item.tenCa + '</span>'
                    : item.tenCa.includes('Chiều')
                    ? '<span class="badge" style="background: #ffedd5; color: #9a3412; border: 1px solid #fed7aa; font-size: 0.68rem;">🌇 ' + item.tenCa + '</span>'
                    : '<span class="badge" style="background: #f5f3ff; color: #6d28d9; border: 1px solid #ddd6fe; font-size: 0.68rem;">🌙 ' + item.tenCa + '</span>';

                const boostNote = item.isBoosted
                    ? '<span class="badge bg-warning text-dark ms-1" style="font-size: 0.62rem;" title="Ngày thường: ' + item.mucNen + ' người">Tăng cường +' + (item.mucNgay - item.mucNen) + '</span>'
                    : '';

                html += '<div class="d-flex align-items-center justify-content-between p-2 rounded-2 bg-white border shadow-2xs">' +
                    '<div class="d-flex align-items-center gap-2">' +
                    shiftBadge +
                    '<div>' +
                    '<span class="fw-bold text-dark" style="font-size: 0.8rem;">' + item.tenChucVu + '</span>' +
                    '<span class="text-muted small ms-1" style="font-size: 0.72rem;">(' + item.tenPhongBan + ')</span>' +
                    boostNote +
                    '</div>' +
                    '</div>' +
                    '<div class="d-flex align-items-center gap-2">' +
                    '<span class="text-muted small" style="font-size: 0.73rem;">Đã xếp: <strong>' + item.hienCo + '/' + item.mucHienTai + '</strong></span>' +
                    '<span class="badge bg-danger-subtle text-danger border border-danger-subtle fw-bold rounded-pill px-2 py-1" style="font-size: 0.72rem;">' +
                    '<i class="bi bi-plus-circle me-1"></i>Cần thêm ' + item.shortage + ' người' +
                    '</span>' +
                    '</div>' +
                    '</div>';
            });

            html += '</div></div></div>';
        } else {
            html = '<div class="alert border-0 rounded-3 shadow-2xs d-flex align-items-center justify-content-between py-2 px-3" ' +
                'style="background: #f0fdf4; border-left: 4px solid #16a34a !important; color: #166534; font-size: 0.76rem;">' +
                '<div class="d-flex align-items-center gap-2">' +
                '<i class="bi bi-check-circle-fill fs-5 text-success"></i>' +
                '<div><strong>Trạng thái ngày ' + formattedDate + ':</strong> Đã bố trí đủ nhân sự cho toàn bộ các ca trực theo định mức vận hành.</div>' +
                '</div>' +
                '<span class="badge bg-success rounded-pill px-2.5 py-1" style="font-size: 0.7rem;">100% Đủ định biên</span>' +
                '</div>';
        }

        container.innerHTML = html;
    }

    function updateDinhBienFooter() {
        const btnSaveText = document.getElementById('btnSaveDinhBienText');
        const footerSummary = document.getElementById('dinhBienFooterSummary');
        const form = document.getElementById('formDinhBien');
        const dateStr = form ? form.dataset.ngay : currentDinhBienDate;

        let changedCount = 0;
        document.querySelectorAll('.dinh-bien-input').forEach(function (input) {
            const cur = parseInt(input.value || '0', 10) || 0;
            if (cur !== dinhBienOriginalValue(input)) changedCount++;
        });
        const changeSuffix = changedCount > 0 ? (' (' + changedCount + ' thay đổi)') : '';

        if (dinhBienMode === 'nen') {
            if (btnSaveText) btnSaveText.textContent = 'Lưu định biên chung' + changeSuffix;
            if (footerSummary) footerSummary.innerHTML = '<i class="bi bi-info-circle text-primary me-1"></i>Đang ở chế độ <strong>Mức Chuẩn Chung</strong> — áp dụng cho tất cả các ngày bình thường.';
        } else {
            const formattedDate = dateStr ? dateStr.split('-').reverse().join('/') : '';
            if (btnSaveText) btnSaveText.textContent = 'Lưu định biên ngày ' + formattedDate + changeSuffix;
            if (footerSummary) footerSummary.innerHTML = '<i class="bi bi-calendar-check text-warning me-1"></i>Đang ở chế độ <strong>Mức Riêng Ngày ' + formattedDate + '</strong> — chỉ lưu phần chênh lệch so với mức chuẩn.';
        }
    }

    const SHIFT_SWAP_DETAILS_MAP = _phancaCfg.shiftSwapDetailsMap || {};
    const CAN_VIEW_EVENT_MODULE = !!_phancaCfg.canViewEventModule;
    const SHIFT_EVENT_DETAILS_MAP = _phancaCfg.shiftEventDetailsMap || {};

    // Hàm mở popup xem chi tiết sự kiện khách sạn gắn với ca trực khi bấm nhãn Trực SK trên Ma trận
    function openMatrixEventDetailModal(maPhanCa, currentHolderName) {
        const list = SHIFT_EVENT_DETAILS_MAP[String(maPhanCa)] || SHIFT_EVENT_DETAILS_MAP[maPhanCa] || [];
        const modalEl = document.getElementById('modalMatrixEventDetail');
        const subtitleEl = document.getElementById('modalMatrixEventSubtitle');
        const bodyEl = document.getElementById('modalMatrixEventBody');
        if (!modalEl || !bodyEl) return;

        if (subtitleEl) {
            subtitleEl.textContent = currentHolderName
                ? `Ca #${maPhanCa} · Nhân sự được điều động: ${currentHolderName}`
                : `Ca #${maPhanCa}`;
        }

        if (list.length === 0) {
            bodyEl.innerHTML = '<div class="alert alert-light border text-muted mb-0">Ca trực này không gắn phân công sự kiện nào.</div>';
        } else {
            bodyEl.innerHTML = list.map(function (ev) {
                const statusBadgeCls = ev.trangThaiSuKien === 'HOAN_THANH'
                    ? 'bg-secondary-subtle text-secondary border-secondary-subtle'
                    : ev.trangThaiSuKien === 'DANG_DIEN_RA'
                    ? 'bg-primary-subtle text-primary border-primary-subtle'
                    : ev.trangThaiSuKien === 'CHO_NGHIEM_THU'
                    ? 'bg-info-subtle text-info-emphasis border-info-subtle'
                    : 'bg-warning-subtle text-warning-emphasis border-warning-subtle';

                const lockHtml = ev.daKhoa
                    ? '<div class="alert alert-secondary border py-2 px-3 mb-3 small d-flex align-items-center gap-2">' +
                      '<i class="bi bi-lock-fill text-secondary"></i><span>' + escapeDinhBienHtml(ev.lyDoKhoa || 'Sự kiện đã khóa phân công.') + '</span></div>'
                    : '';

                return '<div class="card border-0 rounded-3 shadow-xs mb-3 overflow-hidden" style="border: 1px solid #ddd6fe !important;">' +
                    '<div class="card-header bg-white py-2.5 px-3 d-flex flex-wrap align-items-center justify-content-between gap-2 border-bottom">' +
                    '<div class="d-flex align-items-center gap-2 flex-wrap">' +
                    '<span class="badge rounded-pill px-2.5 py-1 fw-bold" style="background:#f5f3ff;color:#6d28d9;border:1px solid #c4b5fd;font-size:0.74rem;">' + escapeDinhBienHtml(ev.maSuKienCode) + '</span>' +
                    '<span class="badge rounded-pill border px-2.5 py-1 fw-semibold ' + statusBadgeCls + '" style="font-size:0.72rem;">' + escapeDinhBienHtml(ev.trangThaiSuKienLabel) + '</span>' +
                    (ev.daKhoa ? '<span class="badge bg-dark-subtle text-dark border rounded-pill px-2 py-0.5" style="font-size:0.68rem;"><i class="bi bi-lock-fill me-1"></i>Đã khóa</span>' : '') +
                    '</div>' +
                    '<span class="small text-muted" style="font-size:0.73rem;">' + escapeDinhBienHtml(ev.loaiDuAn) + '</span>' +
                    '</div>' +
                    '<div class="card-body p-3">' +
                    '<h6 class="fw-bold text-dark font-serif mb-2">' + escapeDinhBienHtml(ev.tenDuAn) + '</h6>' +
                    lockHtml +
                    '<div class="row g-2 small mb-2.5">' +
                    '<div class="col-md-6"><div class="p-2 rounded-3 bg-light border h-100">' +
                    '<div class="text-uppercase text-muted fw-bold" style="font-size:0.64rem;">Vai trò trong sự kiện</div>' +
                    '<div class="fw-bold text-dark mt-0.5">' + escapeDinhBienHtml(ev.vaiTroDuAn) + '</div>' +
                    (ev.nhiemVuCuThe ? '<div class="text-muted mt-0.5" style="font-size:0.74rem;">' + escapeDinhBienHtml(ev.nhiemVuCuThe) + '</div>' : '') +
                    '</div></div>' +
                    '<div class="col-md-6"><div class="p-2 rounded-3 bg-light border h-100">' +
                    '<div class="text-uppercase text-muted fw-bold" style="font-size:0.64rem;">Khung giờ tham gia</div>' +
                    '<div class="fw-bold text-dark mt-0.5"><i class="bi bi-clock text-primary me-1"></i>' + escapeDinhBienHtml(ev.khungGioThamGia) + '</div>' +
                    '<div class="text-muted mt-0.5" style="font-size:0.74rem;">Toàn sự kiện: ' + escapeDinhBienHtml(ev.khungGioSuKien) + '</div>' +
                    '</div></div>' +
                    '</div>' +
                    '<div class="d-flex flex-wrap align-items-center justify-content-between gap-2 pt-2 border-top">' +
                    '<span class="small text-muted"><i class="bi bi-geo-alt-fill text-danger me-1"></i>' + escapeDinhBienHtml(ev.diaDiem) + '</span>' +
                    (CAN_VIEW_EVENT_MODULE
                        ? '<a href="' + escapeDinhBienHtml(ev.chiTietUrl) + '" class="btn btn-xs btn-outline-primary rounded-pill px-3 py-1 fw-semibold"><i class="bi bi-box-arrow-up-right me-1"></i>Xem hồ sơ sự kiện</a>'
                        : '') +
                    '</div>' +
                    '</div>' +
                    '</div>';
            }).join('');
        }

        const modal = bootstrap.Modal.getOrCreateInstance(modalEl);
        modal.show();
    }

    // Hàm mở popup xem chi tiết giao dịch đổi ca khi bấm nhãn Đổi ca trên Ma trận
    function openMatrixSwapDetailModal(maPhanCa, currentHolderName) {
        const list = SHIFT_SWAP_DETAILS_MAP[String(maPhanCa)] || SHIFT_SWAP_DETAILS_MAP[maPhanCa] || [];
        const modalEl = document.getElementById('modalMatrixSwapDetail');
        const subtitleEl = document.getElementById('modalMatrixSwapSubtitle');
        const bodyEl = document.getElementById('modalMatrixSwapBody');
        if (!modalEl || !bodyEl) return;

        if (subtitleEl) {
            subtitleEl.textContent = currentHolderName
                ? `Ca #${maPhanCa} · Người đang đứng lịch: ${currentHolderName}`
                : `Ca #${maPhanCa}`;
        }

        if (list.length === 0) {
            bodyEl.innerHTML = '<div class="alert alert-light border text-muted mb-0">Không tìm thấy thông tin đổi ca cho ca này.</div>';
        } else {
            bodyEl.innerHTML = list.map(function (sw) {
                const statusMeta = sw.trangThai === 'DA_DUYET'
                    ? { label: 'Đã duyệt · Đã hoán đổi ca', cls: 'bg-success-subtle text-success border-success-subtle', icon: 'bi-check-circle-fill' }
                    : sw.trangThai === 'CHO_DUYET'
                    ? { label: 'Đồng nghiệp đã đồng ý · Chờ Quản lý duyệt', cls: 'bg-warning-subtle text-warning-emphasis border-warning-subtle', icon: 'bi-hourglass-split' }
                    : { label: 'Chờ đồng nghiệp phản hồi', cls: 'bg-info-subtle text-info-emphasis border-info-subtle', icon: 'bi-clock-history' };

                return '<div class="card border-0 rounded-3 shadow-xs mb-3 overflow-hidden" style="border: 1px solid #e2e8f0 !important;">' +
                    '<div class="card-header bg-white py-2.5 px-3 d-flex flex-wrap align-items-center justify-content-between gap-2 border-bottom">' +
                    '<span class="badge rounded-pill border px-2.5 py-1 fw-bold ' + statusMeta.cls + '" style="font-size: 0.74rem;">' +
                    '<i class="bi ' + statusMeta.icon + ' me-1"></i>' + statusMeta.label +
                    '</span>' +
                    '<span class="small text-muted" style="font-size: 0.73rem;">Yêu cầu #' + sw.maYeuCau + ' · Gửi lúc ' + escapeDinhBienHtml(sw.ngayGui) + '</span>' +
                    '</div>' +
                    '<div class="card-body p-3">' +
                    '<div class="alert border-0 rounded-2 py-2 px-3 mb-3 fw-semibold" style="background: #f0f9ff; color: #0369a1; font-size: 0.82rem;">' +
                    '<i class="bi bi-info-circle-fill me-1.5"></i>' + escapeDinhBienHtml(sw.tomTat) +
                    '</div>' +
                    '<div class="row g-2 align-items-center mb-3">' +
                    '<div class="col-md-5">' +
                    '<div class="p-2.5 rounded-3 bg-light border h-100">' +
                    '<div class="text-uppercase text-muted fw-bold" style="font-size: 0.65rem;">Người đề nghị đổi ca</div>' +
                    '<div class="fw-bold text-dark mt-0.5" style="font-size: 0.88rem;">' + escapeDinhBienHtml(sw.tenNguoiGui) + '</div>' +
                    '<div class="small text-muted mb-1.5" style="font-size: 0.72rem;">' + escapeDinhBienHtml(sw.chucVuGui) + '</div>' +
                    '<div class="badge bg-white text-dark border fw-semibold" style="font-size: 0.72rem;"><i class="bi bi-calendar2-week text-primary me-1"></i>' + escapeDinhBienHtml(sw.caGuiLabel) + '</div>' +
                    '</div>' +
                    '</div>' +
                    '<div class="col-md-2 text-center">' +
                    '<div class="rounded-circle bg-primary bg-opacity-10 text-primary d-inline-flex align-items-center justify-content-center" style="width: 36px; height: 36px;">' +
                    '<i class="bi bi-arrow-left-right fs-5"></i>' +
                    '</div>' +
                    '</div>' +
                    '<div class="col-md-5">' +
                    '<div class="p-2.5 rounded-3 bg-light border h-100">' +
                    '<div class="text-uppercase text-muted fw-bold" style="font-size: 0.65rem;">Người nhận đổi ca</div>' +
                    '<div class="fw-bold text-dark mt-0.5" style="font-size: 0.88rem;">' + escapeDinhBienHtml(sw.tenNguoiNhan) + '</div>' +
                    '<div class="small text-muted mb-1.5" style="font-size: 0.72rem;">' + escapeDinhBienHtml(sw.chucVuNhan) + '</div>' +
                    '<div class="badge bg-white text-dark border fw-semibold" style="font-size: 0.72rem;"><i class="bi bi-calendar2-week text-success me-1"></i>' + escapeDinhBienHtml(sw.caNhanLabel) + '</div>' +
                    '</div>' +
                    '</div>' +
                    '</div>' +
                    '<div class="small mb-1.5"><strong class="text-secondary">Lý do đổi ca:</strong> ' + escapeDinhBienHtml(sw.lyDo) + '</div>' +
                    (sw.phanHoiNguoiNhan ? '<div class="small mb-1.5"><strong class="text-secondary">Phản hồi đồng nghiệp:</strong> ' + escapeDinhBienHtml(sw.phanHoiNguoiNhan) + '</div>' : '') +
                    (sw.tenNguoiDuyet ? '<div class="small text-success"><strong class="text-secondary">Người duyệt:</strong> ' + escapeDinhBienHtml(sw.tenNguoiDuyet) + (sw.ngayDuyet ? ' (' + escapeDinhBienHtml(sw.ngayDuyet) + ')' : '') + (sw.phanHoiDuyet ? ' — ' + escapeDinhBienHtml(sw.phanHoiDuyet) : '') + '</div>' : '') +
                    '</div>' +
                    '</div>';
            }).join('');
        }

        const modal = bootstrap.Modal.getOrCreateInstance(modalEl);
        modal.show();
    }

    function jumpToEventDemandTab(eventId) {
        const publishModalEl = document.getElementById('modalPublishWeek');
        if (publishModalEl) {
            const inst = bootstrap.Modal.getInstance(publishModalEl);
            if (inst) inst.hide();
        }
        if (typeof switchCalendarViewTab === 'function') {
            switchCalendarViewTab('eventDemand');
        }
        const container = document.getElementById('viewEventDemandContainer');
        if (container) {
            container.scrollIntoView({ behavior: 'smooth', block: 'start' });
        }
        if (eventId && typeof openEventDemandModal === 'function') {
            setTimeout(() => openEventDemandModal(eventId), 260);
        }
    }
    window.jumpToEventDemandTab = jumpToEventDemandTab;

    function jumpToDinhBienEventDate(dateStr) {
        const dayModeBtn = document.querySelector('.dinh-bien-mode-btn[data-mode="ngay"]');
        switchDinhBienMode('ngay', dayModeBtn);
        selectDinhBienDate(dateStr, null);
    }

    function switchDinhBienMode(mode, btn) {
        dinhBienMode = mode;
        document.querySelectorAll('.dinh-bien-mode-btn').forEach(function (b) {
            const isActive = b.dataset.mode === mode;
            b.classList.toggle('active', isActive);
            b.classList.toggle('btn-light', !isActive);
        });

        const weekContainer = document.getElementById('dinhBienWeekDaysContainer');
        if (weekContainer) {
            if (mode === 'ngay') {
                weekContainer.classList.remove('d-none');
            } else {
                weekContainer.classList.add('d-none');
            }
        }

        const hint = document.getElementById('dinhBienModeHint');
        if (hint) {
            hint.innerHTML = mode === 'nen'
                ? '<i class="bi bi-info-circle text-primary me-1"></i>Mức chuẩn áp dụng cho tất cả các ngày trong tuần (nhập 0 để bỏ).'
                : '<i class="bi bi-calendar-day text-warning me-1"></i>Áp riêng cho ngày được chọn bên dưới. Các ngày khác giữ mức chuẩn.';
        }

        renderDinhBienGrid();
    }

    async function selectDinhBienDate(dateStr, btnEl) {
        if (!dateStr) return;
        currentDinhBienDate = dateStr;

        const form = document.getElementById('formDinhBien');
        if (form) form.dataset.ngay = dateStr;

        const ngayInput = document.getElementById('inputDinhBienNgay');
        if (ngayInput) ngayInput.value = dateStr;

        const datePicker = document.getElementById('dinhBienCustomDateInput');
        if (datePicker && datePicker.value !== dateStr) datePicker.value = dateStr;

        // Cập nhật active button
        document.querySelectorAll('.dinh-bien-day-btn').forEach(function (btn) {
            const isMatch = btn.dataset.date === dateStr;
            btn.classList.toggle('btn-primary', isMatch);
            btn.classList.toggle('active', isMatch);
            btn.classList.toggle('shadow-xs', isMatch);
            btn.classList.toggle('btn-outline-secondary', !isMatch);
        });

        // Hiệu ứng mờ nhẹ trong lúc nạp AJAX
        const table = document.getElementById('tableDinhBienMatrix');
        if (table) table.style.opacity = '0.45';

        try {
            const response = await fetch('/PhanCa/GetDinhBienNgayAjax?ngay=' + encodeURIComponent(dateStr));
            if (!response.ok) throw new Error('Network error');
            const data = await response.json();

            if (data && data.success) {
                currentDayEvents = Array.isArray(data.suKiens) ? data.suKiens : [];
                const dayOverridesMap = new Map();
                (data.dinhBienNgay || []).forEach(item => {
                    const key = `${item.maCa}_${item.maChucVu}_${item.maPhongBan ?? ''}`;
                    dayOverridesMap.set(key, item.mucNgay);
                });

                const hienCoMap = new Map();
                (data.hienCo || []).forEach(item => {
                    const key = `${item.maCa}_${item.maChucVu}_${item.maPhongBan ?? ''}`;
                    hienCoMap.set(key, item.soLuong);
                });

                const quanSoMap = new Map();
                (data.quanSoKhaDung || []).forEach(item => {
                    const key = `${item.maChucVu}_${item.maPhongBan ?? ''}`;
                    quanSoMap.set(key, item.soLuong);
                });

                document.querySelectorAll('#tableDinhBienMatrix tr.dinh-bien-row').forEach(function (row) {
                    const key = `${row.dataset.maChucVu}_${row.dataset.maPhongBan ?? ''}`;
                    const qs = quanSoMap.has(key) ? quanSoMap.get(key) : 0;
                    row.dataset.quanSo = qs;
                    const qsNum = row.querySelector('.db-quanso-num');
                    if (qsNum) qsNum.textContent = qs;
                });

                document.querySelectorAll('.dinh-bien-cell').forEach(function (cell) {
                    const key = `${cell.dataset.maCa}_${cell.dataset.maChucVu}_${cell.dataset.maPhongBan ?? ''}`;
                    const mucNgay = dayOverridesMap.has(key) ? dayOverridesMap.get(key) : 0;
                    const hienCo = hienCoMap.has(key) ? hienCoMap.get(key) : 0;

                    cell.dataset.mucNgay = mucNgay;
                    cell.dataset.coRiengNgay = mucNgay > 0 ? '1' : '0';
                    cell.dataset.hienCo = hienCo;

                    const input = cell.querySelector('.dinh-bien-input');
                    if (input) {
                        input.dataset.mucNgay = mucNgay;
                        input.dataset.coRiengNgay = mucNgay > 0 ? '1' : '0';
                        input.dataset.hienCo = hienCo;
                    }
                });
            }
        } catch (err) {
            console.error('Lỗi khi tải định biên ngày:', err);
        } finally {
            if (table) table.style.opacity = '1';
            renderDinhBienGrid();
        }
    }

    function filterDinhBienDepartment(deptId, btnEl) {
        activeDinhBienDeptId = deptId || 'all';
        document.querySelectorAll('.dinh-bien-dept-btn').forEach(function (b) {
            const isMatch = b.dataset.deptId === activeDinhBienDeptId;
            b.classList.toggle('btn-primary', isMatch);
            b.classList.toggle('active', isMatch);
            b.classList.toggle('shadow-xs', isMatch);
            b.classList.toggle('btn-outline-secondary', !isMatch);
        });

        applyDinhBienRowVisibility();
        renderDayDemandAlerts();
    }

    function submitDinhBien(event) {
        const container = document.getElementById('dinhBienCellsContainer');
        const form = document.getElementById('formDinhBien');
        if (!container || !form) { return; }

        container.innerHTML = '';
        const ngayInput = document.getElementById('inputDinhBienNgay');
        ngayInput.value = dinhBienMode === 'ngay'
            ? (form.dataset.ngay || currentDinhBienDate || '')
            : '';

        let soOCoThayDoi = 0;
        const maCaHopLe = new Set();
        let chiSo = 0;

        document.querySelectorAll('.dinh-bien-input').forEach(function (input) {
            const giaTriMoi = parseInt(input.value || '0', 10) || 0;
            const giaTriGoc = dinhBienOriginalValue(input);
            if (giaTriMoi === giaTriGoc) { return; }

            const maCa = parseInt(input.dataset.maCa, 10);
            const maChucVu = parseInt(input.dataset.maChucVu, 10);
            // Bộ phận là chiều thứ ba của khoá định biên; rỗng nghĩa là dòng dùng
            // chung mọi bộ phận. Thiếu trường này thì mọi chức danh trải nhiều bộ
            // phận sẽ ghi đè lên nhau ở cùng một dòng.
            const maPhongBan = input.dataset.maPhongBan || '';
            const coRiengNgay = input.dataset.coRiengNgay === '1';
            const mucNen = parseInt(input.dataset.mucNen || '0', 10);

            // Ở chế độ ngày: gõ đúng bằng mức nền nghĩa là "trả ô này về mặc định",
            // tức xoá dòng đè. Gửi 0 để tầng máy chủ xoá thay vì lưu một dòng thừa.
            let soGui = giaTriMoi;
            if (dinhBienMode === 'ngay' && coRiengNgay && giaTriMoi === mucNen) {
                soGui = 0;
            }

            maCaHopLe.add(maCa);
            const prefix = 'Cells[' + chiSo + '].';
            container.insertAdjacentHTML('beforeend',
                '<input type="hidden" name="' + prefix + 'MaCa" value="' + maCa + '" />' +
                '<input type="hidden" name="' + prefix + 'MaChucVu" value="' + maChucVu + '" />' +
                '<input type="hidden" name="' + prefix + 'MaPhongBan" value="' + maPhongBan + '" />' +
                '<input type="hidden" name="' + prefix + 'SoNguoi" value="' + soGui + '" />');
            chiSo++;
            soOCoThayDoi++;
        });

        if (soOCoThayDoi === 0) {
            event.preventDefault();
            showQuickToast('Không có ô nào thay đổi để lưu.');
            return;
        }
    }

    // Khởi tạo & Kích hoạt lần đầu tải trang
    document.addEventListener('DOMContentLoaded', function () {
        const requestedMode = new URLSearchParams(window.location.search).get('viewMode');
        const savedMode = ['calendar', 'matrix', 'list', 'eventDemand'].includes(requestedMode)
            ? requestedMode : (localStorage.getItem('overtime_phanca_active_tab') || 'calendar');
        switchViewMode(savedMode);

        // Render bộ lịch tháng tương tác trong modal
        renderModalCalendar();

        // Nạp sẵn lưới định biên ở chế độ mức chung, để lần mở đầu tiên đã đúng số.
        renderDinhBienGrid();

        // Cập nhật huy hiệu đủ/thiếu theo thời gian thực khi người dùng gõ số định biên
        document.addEventListener('input', function (e) {
            if (e.target && e.target.classList && e.target.classList.contains('dinh-bien-input')) {
                updateDinhBienCellBadge(e.target);
            }
        });

        // Tự động mở popup Quản lý mẫu ca nếu có query openShiftModal=true
        const urlParams = new URLSearchParams(window.location.search);
        if (urlParams.get('openShiftModal') === 'true') {
            const shiftModalEl = document.getElementById('modalShiftTemplates');
            if (shiftModalEl) {
                const shiftModal = new bootstrap.Modal(shiftModalEl);
                shiftModal.show();
            }
        }

        // Mở lại popup định biên sau khi lưu (SaveDinhBien chuyển hướng kèm cờ).
        if (urlParams.get('openDinhBienModal') === 'true') {
            const dinhBienModalEl = document.getElementById('modalDinhBien');
            if (dinhBienModalEl) {
                // Chế độ mặc định vẫn là "mức chung"; nếu người dùng vừa lưu mức
                // riêng ngày thì máy chủ đã đưa cờ, nhưng không phân biệt được ở URL
                // nên mở lại ở "mức chung" là lựa chọn an toàn (không sửa nhầm ngày).
                new bootstrap.Modal(dinhBienModalEl).show();
            }
        }

        // Tự động làm mới quân số Hiện có mỗi khi mở popup Định Biên Ca (khớp ngay với các ca vừa gán/xóa nhanh)
        document.getElementById('modalDinhBien')?.addEventListener('show.bs.modal', function () {
            if (typeof selectDinhBienDate === 'function' && currentDinhBienDate) {
                selectDinhBienDate(currentDinhBienDate);
            }
        });

        // Khởi tạo trạng thái ca ngày và số đếm trong modal
        onModalDateChanged();
        updateModalSelectedCount();
    });
