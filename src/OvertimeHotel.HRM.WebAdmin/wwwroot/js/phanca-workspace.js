    // =========================================================================
    // ✨ REACT-BITS MOTION & IN-PLACE STATE TRANSITIONS CHO PHÂN CA 24/7
    // =========================================================================

    // 1. Hiệu ứng đếm số CountUp (từ react-bits) khi số liệu KPI cập nhật (hỗ trợ cả tăng và giảm)
    function animateCountUp(element, startValue, targetValue, duration = 450) {
        if (!element) return;
        if (startValue === targetValue) {
            element.textContent = targetValue;
            return;
        }

        const startTime = performance.now();
        element.setAttribute('data-count', targetValue);

        function updateCount(currentTime) {
            const elapsed = currentTime - startTime;
            const progress = Math.min(elapsed / duration, 1);
            // Easing: easeOutCubic
            const easeProgress = 1 - Math.pow(1 - progress, 3);
            const currentCount = Math.round(startValue + (targetValue - startValue) * easeProgress);

            element.textContent = currentCount;

            if (progress < 1) {
                requestAnimationFrame(updateCount);
            } else {
                element.textContent = targetValue;
            }
        }

        requestAnimationFrame(updateCount);
    }

    // 2. Hiệu ứng phát quang vàng kim (Pulse) lướt nhẹ qua thẻ KPI
    function pulseKpiCards() {
        const items = document.querySelectorAll('.kpi-card-item');
        items.forEach((item, idx) => {
            setTimeout(() => {
                item.classList.add('kpi-pulse-active');
                setTimeout(() => {
                    item.classList.remove('kpi-pulse-active');
                }, 380);
            }, idx * 60);
        });
    }

    // 3. Chuyển đổi giữa các chế độ xem với hiệu ứng In-Place Cross-Fade (Mặc định: Cuốn Lịch Tháng 5★)
    function switchViewMode(mode) {
        if (!mode || mode === 'timeline') mode = 'calendar';

        const calendarContainer = document.getElementById('viewCalendarContainer');
        const matrixContainer = document.getElementById('viewMatrixContainer');
        const todayContainer = document.getElementById('viewTodayContainer');
        const listContainer = document.getElementById('viewListContainer');
        const eventDemandContainer = document.getElementById('viewEventDemandContainer');

        const containers = {
            calendar: calendarContainer,
            matrix: matrixContainer,
            today: todayContainer,
            list: listContainer,
            eventDemand: eventDemandContainer
        };

        const tabCalendar = document.getElementById('tabViewCalendar');
        const tabMatrix = document.getElementById('tabViewMatrix');
        const tabList = document.getElementById('tabViewList');
        const tabEventDemand = document.getElementById('tabViewEventDemand');

        const tabs = {
            calendar: tabCalendar,
            matrix: tabMatrix,
            list: tabList,
            eventDemand: tabEventDemand
        };

        Object.keys(tabs).forEach(key => {
            const tab = tabs[key];
            if (tab) {
                if (key === mode) tab.classList.add('active');
                else tab.classList.remove('active');
            }
        });

        // Kích hoạt hiệu ứng in-place-enter cho khung mục tiêu
        Object.keys(containers).forEach(key => {
            const c = containers[key];
            if (!c) return;
            if (key === mode) {
                c.classList.remove('d-none');
                c.classList.remove('in-place-enter');
                void c.offsetWidth; // Force reflow
                c.classList.add('in-place-enter');
            } else {
                c.classList.add('d-none');
            }
        });

        const weekFilter = document.getElementById('matrixWeekFilter');
        if (weekFilter) {
            weekFilter.classList.toggle('d-none', mode !== 'matrix');
            weekFilter.classList.toggle('d-flex', mode === 'matrix');
        }

        const paletteWrap = document.getElementById('quickShiftPaletteWrap');
        if (paletteWrap) {
            paletteWrap.classList.toggle('d-none', mode !== 'matrix' && mode !== 'calendar');
            paletteWrap.classList.toggle('d-flex', mode === 'matrix' || mode === 'calendar');
        }

        localStorage.setItem('overtime_phanca_active_tab', mode);
        localStorage.setItem('overtime_phanca_view_mode', mode);
    }
    window.switchCalendarViewTab = switchViewMode;

    // 4. Nạp tuần tại chỗ qua AJAX - TUYỆT ĐỐI KHÔNG RELOAD TOÀN TRANG
    function loadWeekInPlace(targetWeekDate) {
        const workspace = document.getElementById('scheduleContentWrapper');
        const kpiSidebar = document.getElementById('kpiSidebarContainer');
        const overlay = document.getElementById('workspaceLoadingOverlay');

        if (overlay) overlay.classList.remove('d-none');

        fetch('/PhanCa?week=' + targetWeekDate, {
            headers: { 'X-Requested-With': 'XMLHttpRequest',
                'RequestVerificationToken': document.querySelector('input[name="__RequestVerificationToken"]')?.value || '' }
        })
        .then(response => {
            if (!response.ok) throw new Error('Không thể nạp dữ liệu');
            return response.text();
        })
        .then(html => {
            const parser = new DOMParser();
            const doc = parser.parseFromString(html, 'text/html');

            // 1. Cập nhật khung lịch với hiệu ứng in-place-enter
            const newWorkspace = doc.getElementById('scheduleContentWrapper');
            if (newWorkspace && workspace) {
                workspace.innerHTML = newWorkspace.innerHTML;
                workspace.classList.remove('in-place-enter');
                void workspace.offsetWidth; // Force reflow
                workspace.classList.add('in-place-enter');
            }

            // 2. Cập nhật thanh điều hướng tuần
            const newWeekNav = doc.getElementById('weekNavigationWrapper');
            const currWeekNav = document.getElementById('weekNavigationWrapper');
            if (newWeekNav && currWeekNav) {
                currWeekNav.innerHTML = newWeekNav.innerHTML;
            }

            // 2b. Cập nhật Mini-Calendar Widget (Cuốn lịch nhỏ tháng)
            const newMiniCal = doc.getElementById('miniCalendarWrapper');
            const currMiniCal = document.getElementById('miniCalendarWrapper');
            if (newMiniCal && currMiniCal) {
                currMiniCal.innerHTML = newMiniCal.innerHTML;
            }

            // 2c. Cập nhật Warning Badge
            const newWarn = doc.getElementById('unassignedWarningBadge');
            const currWarn = document.getElementById('unassignedWarningBadge');
            if (newWarn && currWarn) {
                currWarn.innerHTML = newWarn.innerHTML;
            }

            // 3. Cập nhật cảnh báo & trạng thái modal
            onModalDateChanged();

            // 4. Cập nhật URL trình duyệt
            window.history.pushState(null, '', '/PhanCa?week=' + targetWeekDate);

            // 5. Khôi phục chế độ xem và áp dụng bộ lọc
            const currentMode = localStorage.getItem('overtime_phanca_view_mode') || 'matrix';
            switchViewMode(currentMode);
            applyFiltersInPlace();
        })
        .catch(err => {
            console.error('Lỗi nạp tuần tại chỗ:', err);
            window.location.href = '/PhanCa?week=' + targetWeekDate;
        })
        .finally(() => {
            const currentOverlay = document.getElementById('workspaceLoadingOverlay');
            if (currentOverlay) currentOverlay.classList.add('d-none');
        });
    }

    // 4. Thu gọn / Mở rộng nhóm Phòng Ban trong Ma Trận + Tiện ích mật độ & thu gọn toàn bộ
    let allDeptsCollapsed = false;
    function toggleAllDepts() {
        allDeptsCollapsed = !allDeptsCollapsed;
        document.querySelectorAll('.dept-group-header').forEach(header => {
            const deptId = header.getAttribute('data-phongban-id');
            if (!deptId) return;
            document.querySelectorAll('.dept-child-' + deptId).forEach(r => r.classList.toggle('d-none', allDeptsCollapsed));
            const icon = document.getElementById('chevron-dept-' + deptId);
            if (icon) icon.className = allDeptsCollapsed ? 'bi bi-chevron-right text-muted' : 'bi bi-chevron-down text-primary';
        });
        const btn = document.getElementById('btnToggleAllDepts');
        if (btn) {
            btn.innerHTML = allDeptsCollapsed
                ? '<i class="bi bi-arrows-expand me-1"></i>Mở rộng bộ phận'
                : '<i class="bi bi-arrows-collapse me-1"></i>Thu gọn bộ phận';
        }
        if (!allDeptsCollapsed) applyFiltersInPlace();
    }

    function setMatrixDensity(isCompact) {
        const container = document.getElementById('viewMatrixContainer');
        if (container) container.classList.toggle('matrix-compact', !!isCompact);
        document.getElementById('btnMatrixDensityNormal')?.classList.toggle('active', !isCompact);
        document.getElementById('btnMatrixDensityCompact')?.classList.toggle('active', !!isCompact);
        localStorage.setItem('overtime_phanca_matrix_compact', isCompact ? '1' : '0');
    }

    function toggleDeptCollapse(deptId) {
        const rows = document.querySelectorAll('.dept-child-' + deptId);
        const icon = document.getElementById('chevron-dept-' + deptId);

        let isCollapsed = false;
        rows.forEach(r => {
            if (r.classList.contains('d-none')) {
                r.classList.remove('d-none');
            } else {
                r.classList.add('d-none');
                isCollapsed = true;
            }
        });

        if (icon) {
            if (isCollapsed) {
                icon.className = 'bi bi-chevron-right text-muted';
            } else {
                icon.className = 'bi bi-chevron-down text-primary';
            }
        }
    }

    // Hàm tìm kiếm và lọc tức thì trên giao diện (từ khóa, phòng ban, loại ca, chỉ NV có ca, chỉ NV trực sự kiện)
    // 5. Lọc tức thì trên CẢ 3 CỤM (Ma Trận, Ca Trực Hôm Nay, Danh Sách Chi Tiết)
    function applyFiltersInPlace() {
        const keyword = (document.getElementById('filterKeyword')?.value || '').trim().toLowerCase();
        const pbVal = document.getElementById('filterPhongBan')?.value || '';
        const caVal = document.getElementById('filterCa')?.value || '';
        const onlyScheduled = !!document.getElementById('toggleOnlyScheduled')?.checked;
        const onlyEventStaff = !!document.getElementById('toggleOnlyEventStaff')?.checked;

        // ==========================================
        // CỤM 1: MA TRẬN PHÂN CA TUẦN
        // ==========================================
        const matrixRows = document.querySelectorAll('.matrix-emp-row');
        let visibleMatrixEmpCount = 0;
        matrixRows.forEach(row => {
            const rowPb = row.getAttribute('data-phongban-id') || '';
            const rowName = row.getAttribute('data-emp-name') || '';
            const rowId = row.getAttribute('data-emp-id') || '';
            const hasShiftPills = row.querySelectorAll('.shift-pill').length > 0;
            const hasEventPills = row.getAttribute('data-has-events') === 'true' || row.querySelectorAll('.shift-pill[data-has-event="true"]').length > 0;

            const matchPb = !pbVal || rowPb === pbVal;
            const matchKw = !keyword || rowName.includes(keyword) || rowId.includes(keyword);
            const matchScheduled = !onlyScheduled || hasShiftPills;
            const matchEvent = !onlyEventStaff || hasEventPills;

            if (matchPb && matchKw && matchScheduled && matchEvent) {
                row.classList.remove('d-none');
                visibleMatrixEmpCount++;
            } else {
                row.classList.add('d-none');
            }
        });

        const badgeCount = document.getElementById('badgeMatrixCount');
        if (badgeCount) badgeCount.textContent = `${visibleMatrixEmpCount} nhân sự`;

        // Ẩn/hiện tiêu đề phòng ban trong Ma Trận nếu tất cả nhân viên bị ẩn
        document.querySelectorAll('.dept-group-header').forEach(header => {
            const deptId = header.getAttribute('data-phongban-id') || '';
            if (deptId) {
                const childRows = document.querySelectorAll('.matrix-emp-row.dept-child-' + deptId);
                const hasVisible = Array.from(childRows).some(r => !r.classList.contains('d-none'));
                header.style.display = hasVisible ? '' : 'none';
            }
        });

        // Lọc thẻ ca trong Ma trận
        const shiftPills = document.querySelectorAll('.shift-pill');
        shiftPills.forEach(pill => {
            const cardCa = pill.getAttribute('data-ca-id');
            const matchCa = !caVal || cardCa === caVal;
            pill.style.display = matchCa ? 'block' : 'none';
        });

        // Hiển thị thông báo rỗng cho Ma Trận nếu không tìm thấy nhân viên
        const matrixEmpty = document.getElementById('matrixEmptyFilterRow');
        if (matrixEmpty) {
            matrixEmpty.classList.toggle('d-none', visibleMatrixEmpCount > 0);
        }

        // ==========================================
        // CỤM 2: CA TRỰC HÔM NAY (3 CỘT SÁNG, CHIỀU, ĐÊM)
        // ==========================================
        // Duyệt theo DOM thay vì danh sách mã ca cố định: danh mục ca có thể có
        // thêm ca (Ca Hành Chính), lặp cứng ['1','2','3'] sẽ bỏ sót cột thứ tư.
        document.querySelectorAll('.today-col-ca').forEach(col => {
            const colCaId = col.getAttribute('data-ca-id') || '';

            // Nếu người dùng chọn lọc 1 ca cụ thể thì làm mờ các ca khác
            const matchColCa = !caVal || caVal === colCaId;
            if (!matchColCa) {
                col.classList.add('opacity-25');
            } else {
                col.classList.remove('opacity-25');
            }

            const items = col.querySelectorAll('.today-shift-item');
            let visibleItemCount = 0;
            items.forEach(item => {
                const itemPb = item.getAttribute('data-phongban-id') || '';
                const itemName = item.getAttribute('data-emp-name') || '';

                const matchPb = !pbVal || itemPb === pbVal;
                const matchKw = !keyword || itemName.includes(keyword);

                if (matchPb && matchKw) {
                    item.classList.remove('d-none');
                    visibleItemCount++;
                } else {
                    item.classList.add('d-none');
                }
            });

            // Hiển thị thông báo rỗng cho từng ca
            const emptyDb = col.querySelector('.today-empty-db');
            const emptyFilter = col.querySelector('.today-empty-filter');

            if (items.length > 0) {
                if (emptyFilter) emptyFilter.classList.toggle('d-none', visibleItemCount > 0);
            } else {
                if (emptyDb) emptyDb.classList.remove('d-none');
                if (emptyFilter) emptyFilter.classList.add('d-none');
            }
        });

        // ==========================================
        // CỤM 3: DANH SÁCH CHI TIẾT
        // ==========================================
        const listRows = document.querySelectorAll('.list-phanca-row');
        let visibleListCount = 0;
        listRows.forEach(row => {
            const rowPb = row.getAttribute('data-phongban-id') || '';
            const rowCa = row.getAttribute('data-ca-id') || '';
            const rowName = row.getAttribute('data-emp-name') || '';

            const matchPb = !pbVal || rowPb === pbVal;
            const matchCa = !caVal || rowCa === caVal;
            const matchKw = !keyword || rowName.includes(keyword);

            if (matchPb && matchCa && matchKw) {
                row.classList.remove('d-none');
                visibleListCount++;
            } else {
                row.classList.add('d-none');
            }
        });

        const listEmpty = document.getElementById('listEmptyFilterRow');
        if (listEmpty) {
            listEmpty.classList.toggle('d-none', visibleListCount > 0 || listRows.length === 0);
        }

        // Cập nhật số đếm badge tức thì
        const badgeMatrix = document.getElementById('badgeMatrixCount');
        if (badgeMatrix) badgeMatrix.textContent = visibleMatrixEmpCount + ' nhân sự';

        const badgeList = document.getElementById('badgeListCount');
        if (badgeList) badgeList.textContent = visibleListCount + ' lượt';
    }

    // =========================================================================
    // ⚙️ HỆ THỐNG PHÂN CA ĐA NHÂN SỰ & CONFLICT CHECK TRỰC TUYẾN
    // =========================================================================
    const WEEK_SHIFTS_DATA = Array.isArray(window.phancaPageConfig?.weekShiftsData) ? window.phancaPageConfig.weekShiftsData : [];

    // =========================================================================
    // 📅 BỘ LỊCH THÁNG TƯƠNG TÁC TRỰC QUAN TRONG MODAL PHÂN CA
    // =========================================================================
    const _phancaCfg = window.phancaPageConfig || {};
    let modalCalYear = _phancaCfg.modalCalYear || new Date().getFullYear();
    let modalCalMonth = _phancaCfg.modalCalMonth || (new Date().getMonth() + 1); // 1-12
    const modalSelectedDates = new Set(_phancaCfg.weekStartStr ? [_phancaCfg.weekStartStr] : []);
    const TODAY_STR = _phancaCfg.todayStr || '';
    const WEEK_START_STR = _phancaCfg.weekStartStr || '';
    const WEEK_END_STR = _phancaCfg.weekEndStr || '';


    // =========================================================================
    // ⚡ CỤM CÔNG CỤ THÊM NHANH CÁC CA TRỰC TIẾP TRÊN LỊCH MA TRẬN (IN-PLACE AJAX)
    // =========================================================================
    let currentQuickShiftId = null; // null: Chế độ xem an toàn, 1: Sáng, 2: Chiều, 3: Đêm, 0: Xóa ca
    let currentQuickShiftName = '';
    let currentQuickShiftHours = '';

    function setQuickShiftMode(caId, btnElement) {
        // Cơ chế Toggle: nếu bấm lại vào chính ca đang chọn thì tắt về Chế độ Xem An Toàn (null)
        if (caId !== null && currentQuickShiftId === caId) {
            caId = null;
            btnElement = document.getElementById('btnQuickModeSafe');
        }

        currentQuickShiftId = caId;

        document.querySelectorAll('.quick-palette-btn').forEach(btn => {
            btn.classList.remove('active-palette-btn', 'btn-primary');
            btn.classList.add('btn-light');
        });

        if (btnElement) {
            btnElement.classList.remove('btn-light');
            btnElement.classList.add('active-palette-btn');
            currentQuickShiftName = btnElement.getAttribute('data-ten-ca') || '';
            currentQuickShiftHours = btnElement.getAttribute('data-gio') || '';
        } else if (caId === null) {
            const safeBtn = document.getElementById('btnQuickModeSafe');
            if (safeBtn) {
                safeBtn.classList.remove('btn-light');
                safeBtn.classList.add('active-palette-btn');
            }
        }

        const matrixContainer = document.getElementById('viewMatrixContainer');
        if (matrixContainer) {
            matrixContainer.classList.toggle('matrix-paint-active', caId !== null);
        }

        const badge = document.getElementById('quickModeStatusBadge');
        if (badge) {
            if (caId === null) {
                badge.className = 'phanca-quick-status-slot bg-light text-secondary border';
                badge.innerHTML = '<i class="bi bi-shield-check text-success"></i><span>Chế độ chỉ xem</span>';
                badge.title = 'Đang ở chế độ chỉ xem an toàn';
            } else if (caId === 0) {
                badge.className = 'phanca-quick-status-slot bg-danger-subtle text-danger border border-danger-subtle';
                badge.innerHTML = '<i class="bi bi-eraser-fill"></i><span>Xóa ca · bấm ô</span>';
                badge.title = 'Chế độ xóa ca: bấm vào ô lịch để hủy ca (bấm lại để tắt)';
            } else {
                badge.className = 'phanca-quick-status-slot bg-primary-subtle text-primary border border-primary-subtle';
                badge.innerHTML = `<i class="bi bi-lightning-charge-fill text-warning"></i><span>Gán: ${escapeShiftHtml(currentQuickShiftName)}</span>`;
                badge.title = `Đang chọn ${currentQuickShiftName} (${currentQuickShiftHours}): bấm vào ô lịch để gán`;
            }
        }
    }

    function handleCellClick(e, maNhanVien, ngayLamViec, hoTen, cellId) {
        if (e) {
            e.stopPropagation();
        }

        if (ngayLamViec < TODAY_STR) {
            showQuickToast('⚠️ Không thể phân ca hoặc sửa ca cho ngày trong quá khứ (' + ngayLamViec + ').');
            return;
        }

        // Chống bấm nhầm: Nếu đang ở Chế độ xem an toàn (chưa kích hoạt ca nào)
        if (currentQuickShiftId === null) {
            // Không liệt kê tên ca cụ thể: danh mục ca thêm/bớt được, câu nhắc
            // cố định "Sáng/Chiều/Đêm" sẽ sai ngay khi có ca mới.
            showQuickToast(`💡 Đang ở Chế độ xem an toàn. Vui lòng chọn một ca ở thanh trên nếu muốn gán nhanh.`);
            return;
        }

        const cellEl = document.getElementById(cellId);

        // Chế độ Xóa ca (currentQuickShiftId === 0): cho phép xóa ngay cả khi ô bị gắn data-can-assign="false"
        // (ví dụ HĐ vừa hết hạn nhưng vẫn còn ca cũ cần dọn), và báo nhẹ nếu ô vốn đã trống.
        if (currentQuickShiftId === 0) {
            const hasShift = cellEl && cellEl.querySelector('.shift-pill');
            if (!hasShift) {
                showQuickToast(`Ô ngày ${ngayLamViec} của ${hoTen} hiện đang trống, không có ca để xóa.`);
                return;
            }
            executeQuickAssign(maNhanVien, ngayLamViec, 0, cellId, hoTen);
            return;
        }

        if (cellEl && cellEl.getAttribute('data-can-assign') === 'false') {
            const reason = cellEl.getAttribute('data-disabled-reason') || 'Nhân viên không có hợp đồng lao động có hiệu lực vào ngày này.';
            showQuickToast('⚠️ ' + reason);
            return;
        }

        executeQuickAssign(maNhanVien, ngayLamViec, currentQuickShiftId, cellId, hoTen);
    }

    let pendingShiftReasonCallback = null;

    function fillQuickShiftReason(text) {
        const input = document.getElementById('inputShiftChangeReason');
        const err = document.getElementById('shiftReasonError');
        if (input) {
            input.value = text;
            input.focus();
        }
        if (err) err.classList.add('d-none');
    }

    function openShiftChangeReasonModal(message, onConfirm) {
        pendingShiftReasonCallback = onConfirm;
        const subtitle = document.getElementById('shiftReasonModalSubtitle');
        const input = document.getElementById('inputShiftChangeReason');
        const err = document.getElementById('shiftReasonError');
        if (subtitle) subtitle.textContent = message || 'Vui lòng nhập lý do hủy / đổi ca (tối đa 500 ký tự).';
        if (input) input.value = '';
        if (err) err.classList.add('d-none');

        const modalEl = document.getElementById('modalShiftChangeReason');
        if (!modalEl) return;
        const modal = bootstrap.Modal.getInstance(modalEl) || new bootstrap.Modal(modalEl);
        modal.show();
        setTimeout(() => { if (input) input.focus(); }, 250);
    }
    window.openShiftChangeReasonModal = openShiftChangeReasonModal;

    document.getElementById('btnConfirmShiftChangeReason')?.addEventListener('click', function () {
        const input = document.getElementById('inputShiftChangeReason');
        const err = document.getElementById('shiftReasonError');
        const reason = (input?.value || '').trim();
        if (!reason || reason.length > 500) {
            if (err) err.classList.remove('d-none');
            input?.focus();
            return;
        }
        if (err) err.classList.add('d-none');
        const modalEl = document.getElementById('modalShiftChangeReason');
        const modal = modalEl ? bootstrap.Modal.getInstance(modalEl) : null;
        if (modal) modal.hide();

        const cb = pendingShiftReasonCallback;
        pendingShiftReasonCallback = null;
        if (typeof cb === 'function') cb(reason);
    });

    function confirmShiftCancellation(form) {
        if (form.dataset.reasonConfirmed === '1') {
            form.dataset.reasonConfirmed = '';
            return true;
        }
        openShiftChangeReasonModal('Nhập lý do hủy ca trực để lưu nhật ký quản trị.', function (reason) {
            form.elements.changeReason.value = reason;
            form.dataset.reasonConfirmed = '1';
            form.submit();
        });
        return false;
    }

    function escapeShiftHtml(str) {
        return String(str ?? '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function applyLiveStaffingSnapshot(snapshot) {
        if (!snapshot) return;

        // 1. Cập nhật số ca trực trên tiêu đề cột ngày trong Ma Trận Tuần
        if (snapshot.targetDate) {
            const dayBtn = document.querySelector(`[data-matrix-day-count="${snapshot.targetDate}"]`);
            if (dayBtn) {
                const cnt = Number(snapshot.targetDayShiftCount || 0);
                dayBtn.innerHTML = `<i class="bi bi-people-fill me-1"></i>${cnt > 0 ? `${cnt} ca trực` : 'Trống ca'}`;
                dayBtn.classList.toggle('btn-outline-primary', cnt > 0);
                dayBtn.classList.toggle('fw-semibold', cnt > 0);
                dayBtn.classList.toggle('btn-light', cnt <= 0);
                dayBtn.classList.toggle('text-muted', cnt <= 0);
                dayBtn.classList.toggle('border', cnt <= 0);
            }
        }

        // 1b. Cập nhật tổng số ca tuần trên thanh tiêu đề đầu trang
        const headerWeekShiftsEl = document.getElementById('headerWeekShiftCount');
        if (headerWeekShiftsEl && typeof snapshot.totalWeekShifts === 'number') {
            headerWeekShiftsEl.textContent = String(snapshot.totalWeekShifts);
        }

        // 2. Cập nhật badge đỏ trên nút "Định Biên Ca" = tổng lượt người thiếu định biên trong tuần
        // (giảm ngay lập tức -1 cho mỗi 1 ca bạn xếp đúng vào vị trí thiếu, bất kể ngày nào trong tuần!)
        const badgeTongThieu = document.getElementById('dinhBienTongThieuBadge');
        const scopedList = Array.isArray(snapshot.scopedWeekShortages) ? snapshot.scopedWeekShortages : [];
        const missingHeads = typeof snapshot.scopedWeekMissingHeads === 'number'
            ? snapshot.scopedWeekMissingHeads
            : scopedList.length;
        if (badgeTongThieu) {
            if (missingHeads > 0) {
                badgeTongThieu.textContent = String(missingHeads);
                badgeTongThieu.classList.remove('d-none');
                badgeTongThieu.setAttribute('title', `Tuần này còn ${scopedList.length} vị trí thiếu định biên (thiếu ${missingHeads} lượt người)`);
                badgeTongThieu.classList.remove('kpi-pulse-active');
                void badgeTongThieu.offsetWidth;
                badgeTongThieu.classList.add('kpi-pulse-active');
                setTimeout(() => badgeTongThieu.classList.remove('kpi-pulse-active'), 550);
            } else {
                badgeTongThieu.textContent = '0';
                badgeTongThieu.classList.add('d-none');
            }
        }

        // 3. Cập nhật dải cảnh báo thiếu định biên gọn 1 dòng ở đầu trang
        const bannerHost = document.getElementById('weeklyStaffingShortageContainer');
        if (bannerHost) {
            const weekLabel = snapshot.weekLabel || bannerHost.dataset.weekLabel || '';

            if (scopedList.length === 0) {
                bannerHost.innerHTML = '';
            } else {
                const tooltip = escapeShiftHtml(scopedList.slice(0, 6).join(' • '));
                bannerHost.innerHTML = `
                    <div class="phanca-alert-pill phanca-alert-pill--danger" title="${tooltip}">
                        <i class="bi bi-exclamation-octagon-fill text-danger"></i>
                        <span>Thiếu định biên: <strong>${scopedList.length} vị trí</strong> (${missingHeads} lượt · ${escapeShiftHtml(weekLabel)})</span>
                        <button type="button" class="phanca-alert-pill-link" data-bs-toggle="modal" data-bs-target="#modalDinhBien">
                            Đối chiếu <i class="bi bi-arrow-right"></i>
                        </button>
                    </div>`;
            }
        }

        // 4. Đồng bộ số liệu & trạng thái khóa nút trong modal Công Bố Lịch Tuần (#modalPublishWeek)
        const totalShiftsEl = document.getElementById('publishModalTotalShifts');
        if (totalShiftsEl && typeof snapshot.totalWeekShifts === 'number') {
            totalShiftsEl.textContent = String(snapshot.totalWeekShifts);
        }

        const shortageCountEl = document.getElementById('publishModalShortageCount');
        const shortageBoxEl = document.getElementById('publishModalShortageBox');
        const allShortages = Array.isArray(snapshot.allWeekShortages) ? snapshot.allWeekShortages : [];
        const totalShortages = allShortages.length;
        if (shortageCountEl) {
            shortageCountEl.textContent = String(totalShortages);
            shortageCountEl.classList.toggle('text-danger', totalShortages > 0);
            shortageCountEl.classList.toggle('text-success', totalShortages === 0);
        }
        if (shortageBoxEl) {
            if (totalShortages === 0) {
                shortageBoxEl.innerHTML = '';
            } else {
                const itemsHtml = allShortages.slice(0, 5)
                    .map(item => `<li>${escapeShiftHtml(item)}</li>`)
                    .join('');
                const extraHtml = totalShortages > 5
                    ? `<li class="fw-semibold">...và ${totalShortages - 5} vị trí khác trong tuần.</li>`
                    : '';
                shortageBoxEl.innerHTML = `
                    <div class="alert alert-danger border-0 rounded-3 p-3 mb-3 shadow-xs" style="font-size: 0.8rem;">
                        <div class="d-flex align-items-start gap-2">
                            <i class="bi bi-shield-exclamation text-danger fs-5 flex-shrink-0 mt-0.5"></i>
                            <div>
                                <div class="fw-bold text-danger mb-1">
                                    Không thể công bố lịch tuần: còn ${totalShortages} vị trí chưa đạt định biên tối thiểu!
                                </div>
                                <div class="text-dark mb-1.5">Vui lòng phân bổ thêm nhân sự hoặc điều chỉnh định biên trước khi công bố lịch:</div>
                                <ul class="mb-0 ps-3 small text-secondary">${itemsHtml}${extraHtml}</ul>
                            </div>
                        </div>
                    </div>`;
            }
        }

        const eventGapEl = document.getElementById('publishModalEventGapCount');
        const eventGaps = Number(eventGapEl?.dataset.eventGapCount || 0);
        const isBlocked = totalShortages > 0 || eventGaps > 0;
        const publishBtn = document.getElementById('btnConfirmPublishWeek');
        const publishReason = document.getElementById('publishModalReasonInput');
        if (publishBtn) publishBtn.disabled = isBlocked;
        if (publishReason) publishReason.disabled = isBlocked;
    }
    window.applyLiveStaffingSnapshot = applyLiveStaffingSnapshot;

    // Hàm gọi API POST /PhanCa/QuickAssignAjax để gán mới, đổi ca hoặc xóa ca nhanh (maCa = 0) ngay trên ô ma trận
    function executeQuickAssign(maNhanVien, ngayLamViec, maCa, cellId, hoTen, providedReason) {
        if (ngayLamViec < TODAY_STR) {
            showQuickToast('⚠️ Không thể phân ca hoặc sửa ca cho ngày trong quá khứ (' + ngayLamViec + ').');
            return;
        }

        const targetCell = document.getElementById(cellId);
        if (!targetCell) return;

        const changeReason = typeof providedReason === 'string' ? providedReason.trim() : '';
        const originalContent = targetCell.innerHTML;
        targetCell.innerHTML = `
            <div class="d-flex align-items-center justify-content-center py-3">
                <span class="spinner-border spinner-border-sm text-primary" role="status"></span>
            </div>`;

        fetch('/PhanCa/QuickAssignAjax', {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'X-Requested-With': 'XMLHttpRequest',
                'RequestVerificationToken': document.querySelector('input[name="__RequestVerificationToken"]')?.value || ''
            },
            body: JSON.stringify({
                maNhanVien: maNhanVien,
                ngayLamViec: ngayLamViec,
                maCa: maCa,
                changeReason: changeReason
            })
        })
        .then(res => res.json())
        .then(data => {
            if (!data.success) {
                targetCell.innerHTML = originalContent;
                if (data.requiresReason) {
                    openShiftChangeReasonModal(data.message, function (reason) {
                        executeQuickAssign(maNhanVien, ngayLamViec, maCa, cellId, hoTen, reason);
                    });
                    return;
                }
                showQuickToast('⚠️ ' + (data.message || 'Lỗi khi cập nhật ca trực.'));
                return;
            }

            const publicationWarning = document.querySelector('[data-week-publication-warning]');
            if (publicationWarning) publicationWarning.hidden = false;
            const safeHoTenJs = String(hoTen || '').replace(/\\/g, '\\\\').replace(/'/g, "\\'");
            if (data.action === 'removed') {
                targetCell.innerHTML = `
                    <button type="button" class="btn-quick-slot"
                            onclick="event.stopPropagation(); handleCellClick(event, ${maNhanVien}, '${ngayLamViec}', '${safeHoTenJs}', '${cellId}')"
                            title="Bấm để gán ca nhanh cho ${escapeShiftHtml(hoTen)}">
                        <i class="bi bi-plus-lg"></i>
                    </button>`;

                const idx = WEEK_SHIFTS_DATA.findIndex(s => s.empId === maNhanVien && s.date === ngayLamViec);
                if (idx >= 0) WEEK_SHIFTS_DATA.splice(idx, 1);
                syncModalShiftCache(maNhanVien, ngayLamViec, null);
                showQuickToast(data.staffingWarning ? data.staffingWarning : `✓ Đã xóa ca trực của ${hoTen} ngày ${ngayLamViec}`);
            } else {
                const kind = data.sacThai || 'morning';
                const isNight = kind === 'night';
                const pillClass = kind === 'office' ? 'shift-pill-office'
                    : isNight ? 'shift-pill-night'
                    : (kind === 'afternoon' ? 'shift-pill-afternoon' : 'shift-pill-morning');
                // Chỉ lấy tên icon: màu đã do .shift-pill-* quyết định, thêm
                // text-warning/text-primary vào đây sẽ đè màu chữ của cả ô.
                const iconClass = kind === 'office' ? 'bi-briefcase-fill'
                    : isNight ? 'bi-moon-stars-fill'
                    : (kind === 'afternoon' ? 'bi-cloud-sun-fill' : 'bi-brightness-high-fill');
                const shortTenCa = (data.tenCa && data.tenCa.includes('(')) ? data.tenCa.split('(')[0].trim() : data.tenCa;

                targetCell.innerHTML = `
                    <div class="shift-pill ${pillClass} mb-1 position-relative text-start shadow-sm in-place-enter kpi-pulse-active"
                         data-ca-id="${data.maCa}">
                        <div class="d-flex align-items-center justify-content-between mb-1 gap-1">
                            <strong class="d-inline-flex align-items-center gap-1 text-truncate" style="min-width: 0; font-size: 0.72rem;" title="${escapeShiftHtml(data.tenCa)}">
                                <i class="bi ${iconClass} flex-shrink-0"></i>
                                <span class="text-truncate">${escapeShiftHtml(shortTenCa)}</span>
                            </strong>
                            <button type="button" class="btn btn-link text-muted p-0 border-0 flex-shrink-0 shift-delete-btn"
                                    onclick="event.stopPropagation(); executeQuickAssign(${maNhanVien}, '${ngayLamViec}', 0, '${cellId}', '${safeHoTenJs}')"
                                    title="Xóa ca nhanh (1 chạm)">
                                <i class="bi bi-x-circle-fill text-danger text-opacity-75"></i>
                            </button>
                        </div>
                        <div class="small opacity-85 font-monospace" style="font-size: 0.65rem;">
                            ${escapeShiftHtml(data.gioBatDau)} - ${escapeShiftHtml(data.gioKetThuc)}
                        </div>
                        ${isNight ? '<span class="badge bg-warning text-dark px-1 mt-1" style="font-size: 0.55rem;">+30% đêm</span>' : ''}
                        ${data.coTangCa ? `<span class="badge bg-danger text-white border border-danger px-1.5 py-0.5 mt-1 ms-1 fw-bold" style="font-size: 0.7rem; line-height: 1.1;" title="Tăng ca: +${data.gioTangCaDuKien}h. ${escapeShiftHtml(data.ghiChuOt || '')}"><i class="bi bi-clock-history"></i> +${data.gioTangCaDuKien}h OT</span>` : ''}
                    </div>`;

                const existingIdx = WEEK_SHIFTS_DATA.findIndex(s => s.empId === maNhanVien && s.date === ngayLamViec);
                const shiftObj = {
                    maPhanCa: data.maPhanCa,
                    empId: maNhanVien,
                    date: ngayLamViec,
                    maCa: data.maCa,
                    tenCa: data.tenCa,
                    time: `${data.gioBatDau} - ${data.gioKetThuc}`,
                    gioBatDau: data.gioBatDau,
                    gioKetThuc: data.gioKetThuc,
                    quaDem: !!data.quaDem,
                    sacThai: kind,
                    empName: data.hoTen || hoTen,
                    empCode: 'NV-' + maNhanVien,
                    maChucVu: data.maChucVu,
                    tenChucVu: data.tenChucVu,
                    maPhongBan: data.maPhongBan,
                    tenPhongBan: data.tenPhongBan,
                    coTangCa: !!data.coTangCa,
                    gioTangCaDuKien: data.gioTangCaDuKien || 0,
                    ghiChuOt: data.ghiChuOt || ''
                };
                if (existingIdx >= 0) {
                    WEEK_SHIFTS_DATA[existingIdx] = shiftObj;
                } else {
                    WEEK_SHIFTS_DATA.push(shiftObj);
                }
                syncModalShiftCache(maNhanVien, ngayLamViec, shiftObj);

                setTimeout(() => {
                    const p = targetCell.querySelector('.kpi-pulse-active');
                    if (p) p.classList.remove('kpi-pulse-active');
                }, 600);

                showQuickToast(data.staffingWarning ? data.staffingWarning : `✓ Đã gán ${shortTenCa} cho ${hoTen} ngày ${ngayLamViec}`);
            }

            if (data.staffingSnapshot) {
                applyLiveStaffingSnapshot(data.staffingSnapshot);
            }
            updateUnassignedCountBadge();
        })
        .catch(err => {
            console.error('Lỗi khi gán ca trực tiếp:', err);
            targetCell.innerHTML = originalContent;
            showQuickToast('⚠️ Lỗi kết nối khi cập nhật ca trực: ' + err.message);
        });
    }

    function updateUnassignedCountBadge() {
        const badge = document.getElementById('unassignedWarningBadge');
        if (!badge) return;

        const totalEmp = Number(_phancaCfg.totalEmp || 0);
        const totalRequiredSlots = totalEmp * 7;
        const currentAssigned = WEEK_SHIFTS_DATA.length;
        const remaining = totalRequiredSlots - currentAssigned;

        if (remaining > 0) {
            badge.innerHTML = `
                <span class="badge bg-warning-subtle text-warning-emphasis border border-warning-subtle px-3 py-1 rounded-pill fw-semibold" style="font-size: 0.72rem;">
                    <i class="bi bi-exclamation-triangle-fill text-warning me-1"></i> ${remaining} vị trí chưa xếp
                </span>`;
        } else {
            badge.innerHTML = `
                <span class="badge bg-success-subtle text-success border border-success-subtle px-3 py-1 rounded-pill fw-semibold" style="font-size: 0.72rem;">
                    <i class="bi bi-check-circle-fill text-success me-1"></i> Đã phủ kín 100%
                </span>`;
        }
    }

    function showQuickToast(msg) {
        let toast = document.getElementById('quickShiftToast');
        if (!toast) {
            toast = document.createElement('div');
            toast.id = 'quickShiftToast';
            toast.className = 'position-fixed top-0 end-0 p-3';
            toast.style.zIndex = '1090';
            toast.style.marginTop = '72px';
            toast.style.minWidth = '460px';
            toast.style.maxWidth = '560px';
            toast.innerHTML = `
                <div id="quickToastCard" class="toast align-items-center text-white bg-dark border-0 shadow-lg rounded-4" role="alert" aria-live="assertive" aria-atomic="true">
                    <div class="d-flex">
                        <div class="toast-body fw-semibold d-flex align-items-center gap-3" style="font-size: 1rem; line-height: 1.45; padding: 1.1rem 1.2rem;">
                            <i class="bi bi-check2-circle text-warning" style="font-size: 1.6rem;"></i>
                            <span id="quickToastMsg"></span>
                        </div>
                        <button type="button" class="btn-close btn-close-white me-3 ms-2 m-auto" data-bs-dismiss="toast" aria-label="Close" style="font-size: 1.1rem;"></button>
                    </div>
                </div>`;
            document.body.appendChild(toast);
        }
        document.getElementById('quickToastMsg').textContent = msg;
        const toastEl = document.getElementById('quickToastCard');
        if (window.bootstrap && bootstrap.Toast) {
            const bsToast = new bootstrap.Toast(toastEl, { delay: 3500 });
            bsToast.show();
        }
    }

