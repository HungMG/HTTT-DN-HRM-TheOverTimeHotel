        (function () {
            const tableHost = document.querySelector('[data-giai-trinh-table]');
            const filterForm = document.querySelector('[data-giai-trinh-filter]');
            const filterTab = document.getElementById('filterTab');
            const loadingBar = document.getElementById('giaiTrinhLoadingBar');
            const containerFilterStatus = document.getElementById('containerFilterStatus');
            const keywordInput = document.getElementById('filterKeyword');
            const feedbackBanner = document.getElementById('gtFeedbackBanner');
            const feedbackText = document.getElementById('gtFeedbackText');

            const modalEl = document.getElementById('giaiTrinhActionModal');
            const modal = modalEl ? new bootstrap.Modal(modalEl) : null;
            const detailModalEl = document.getElementById('modalExplanationDetail');
            const detailModal = detailModalEl ? new bootstrap.Modal(detailModalEl) : null;
            const noteEl = document.getElementById('giaiTrinhActionNote');
            const noteRequiredMark = document.getElementById('noteRequiredMark');
            const errorEl = document.getElementById('giaiTrinhActionError');
            const confirmBtn = document.getElementById('giaiTrinhActionConfirm');
            const modalTitle = document.getElementById('giaiTrinhActionTitle');
            const modalBadge = document.getElementById('giaiTrinhActionBadge');
            const modalHint = document.getElementById('giaiTrinhActionHint');
            const modalBanner = document.getElementById('giaiTrinhActionBanner');
            const modalStaffName = document.getElementById('modalStaffName');
            const modalShiftContext = document.getElementById('modalShiftContext');

            let pending = null;
            let activeDetail = null;

            // Hàm mở popup chi tiết giải trình: gọi GET /GiaiTrinhChamCong/ChiTiet?id=... nạp đối chiếu giờ, sự kiện và nhật ký 2 cấp
            async function openExplanationDetail(id) {
                try {
                    const response = await fetch('/GiaiTrinhChamCong/ChiTiet?id=' + id, {
                        headers: { 'X-Requested-With': 'XMLHttpRequest' }
                    });
                    const result = await response.json();
                    if (!response.ok || !result.success || !result.data) {
                        showFeedback(result.message || 'Không thể tải chi tiết hồ sơ giải trình.', false);
                        return;
                    }

                    const d = result.data;
                    activeDetail = d;
                    document.getElementById('modalExplanationDetailTitle').textContent = `Chi tiết giải trình #${d.maGiaiTrinh}`;

                    const stEl = document.getElementById('gtDtlStatus');
                    const stMap = {
                        CHO_QUAN_LY: 'att-status--warning',
                        CHO_HR: 'att-status--info',
                        DA_DUYET: 'att-status--success',
                        TU_CHOI: 'att-status--danger'
                    };
                    stEl.className = 'att-status ' + (stMap[d.trangThai] || 'att-status--muted');
                    stEl.textContent = d.trangThaiNhan || d.trangThai;
                    document.getElementById('gtDtlLockedBadge')?.classList.toggle('d-none', !d.kyLuongDaKhoa);
                    document.getElementById('gtDtlSentAt').textContent = 'Gửi lúc ' + d.ngayGui;

                    document.getElementById('gtDtlEmpName').textContent = d.hoTen;
                    document.getElementById('gtDtlEmpCode').textContent = d.maNhanVienFormat;
                    document.getElementById('gtDtlDept').textContent = d.tenPhongBan;
                    document.getElementById('gtDtlPos').textContent = d.tenChucVu;
                    document.getElementById('gtDtlShift').textContent = d.tenCa + (d.quaDem ? ' · +30% Đêm' : '');
                    document.getElementById('gtDtlShiftHours').textContent = `${d.ngayLamViec} · ${d.gioCa}`;

                    const evCard = document.getElementById('gtDtlEventCard');
                    if (d.coSuKien && d.suKien) {
                        const ev = d.suKien;
                        document.getElementById('gtDtlEventName').textContent = `SK-${ev.maDuAn} · ${ev.tenSuKien} (${ev.trangThaiSuKien})`;
                        document.getElementById('gtDtlEventType').textContent = ev.loaiSuKien || '—';
                        document.getElementById('gtDtlEventRole').textContent = ev.vaiTro || '—';
                        document.getElementById('gtDtlEventVenue').textContent = ev.diaDiem || '—';
                        document.getElementById('gtDtlEventWindow').textContent = ev.khungGioPhanCong || '—';
                        document.getElementById('gtDtlEventHours').textContent = ev.soGioThucTe != null
                            ? `${ev.soGioThucTe} giờ`
                            : (ev.tinhTheoGio ? 'Chưa nghiệm thu giờ công' : 'Phụ cấp sự kiện');
                        document.getElementById('gtDtlEventRating').textContent = ev.danhGia || '—';
                        const linkEl = document.getElementById('gtDtlEventLink');
                        if (linkEl && ev.chiTietUrl) {
                            linkEl.href = ev.chiTietUrl;
                            linkEl.classList.remove('d-none');
                        } else {
                            linkEl?.classList.add('d-none');
                        }
                        evCard?.classList.remove('d-none');
                    } else {
                        evCard?.classList.add('d-none');
                    }

                    document.getElementById('gtDtlCurIn').textContent = d.gioVaoHienTai;
                    document.getElementById('gtDtlCurOut').textContent = d.gioRaHienTai;
                    document.getElementById('gtDtlMethod').textContent = d.phuongThucHienTai;
                    document.getElementById('gtDtlCurMetrics').textContent = `Trễ ${d.phutDiTreHienTai}p · Sớm ${d.phutVeSomHienTai}p · OT ${d.gioOtHienTai}h`;

                    document.getElementById('gtDtlPropIn').textContent = d.gioDeXuatVao;
                    document.getElementById('gtDtlPropOut').textContent = d.gioDeXuatRa;
                    document.getElementById('gtDtlReason').textContent = d.lyDo || '—';

                    const evWrap = document.getElementById('gtDtlEvidenceWrap');
                    if (d.minhChung) {
                        document.getElementById('gtDtlEvidence').textContent = d.minhChung;
                        evWrap?.classList.remove('d-none');
                    } else {
                        evWrap?.classList.add('d-none');
                    }

                    document.getElementById('gtDtlMgrName').textContent = d.tenQuanLy || (d.trangThai === 'CHO_QUAN_LY' ? 'Đang chờ xác minh' : '—');
                    document.getElementById('gtDtlMgrTime').textContent = d.ngayQuanLy || '';
                    document.getElementById('gtDtlMgrNote').textContent = d.yKienQuanLy ? `“${d.yKienQuanLy}”` : '';

                    document.getElementById('gtDtlHrName').textContent = d.tenHr || (d.trangThai === 'CHO_HR' ? 'Đang chờ HR phê duyệt' : 'Chưa xử lý');
                    document.getElementById('gtDtlHrTime').textContent = d.ngayHr || '';
                    document.getElementById('gtDtlHrNote').textContent = d.yKienHr ? `“${d.yKienHr}”` : '';

                    const footerHint = document.getElementById('gtDtlFooterHint');
                    if (d.laCuaMinh && (d.trangThai === 'CHO_QUAN_LY' || d.trangThai === 'CHO_HR')) {
                        footerHint.textContent = 'Hồ sơ của chính bạn nên cần cấp trên hoặc HR xác minh và duyệt thay.';
                    } else if (d.kyLuongDaKhoa) {
                        footerHint.textContent = 'Kỳ lương đã khóa sổ: khi HR duyệt, chênh lệch sẽ tự động kết chuyển truy lĩnh sang kỳ mở tiếp theo.';
                    } else {
                        footerHint.textContent = 'Chỉ bước HR xác nhận mới ghi đè bảng chấm công và tự động tính lại phiếu lương nháp.';
                    }

                    const btnVerify = document.getElementById('gtDtlBtnVerify');
                    const btnConfirm = document.getElementById('gtDtlBtnConfirm');
                    const btnReject = document.getElementById('gtDtlBtnReject');
                    btnVerify?.classList.toggle('d-none', !d.coTheXacMinhC1);
                    btnConfirm?.classList.toggle('d-none', !d.coTheDuyetC2);
                    if (btnConfirm) {
                        btnConfirm.className = 'att-row-btn ' + (d.kyLuongDaKhoa ? 'att-row-btn--warn' : 'att-row-btn--navy') + (d.coTheDuyetC2 ? '' : ' d-none');
                        const txt = document.getElementById('gtDtlBtnConfirmText');
                        if (txt) txt.textContent = d.kyLuongDaKhoa ? 'Duyệt & Truy lĩnh' : 'Duyệt & Chốt công';
                    }
                    btnReject?.classList.toggle('d-none', !(d.coTheXacMinhC1 || d.coTheDuyetC2));

                    detailModal?.show();
                } catch (e) {
                    showFeedback('Không thể tải chi tiết giải trình: ' + e.message, false);
                }
            }

            document.getElementById('gtDtlBtnVerify')?.addEventListener('click', function () {
                if (!activeDetail) return;
                detailModal?.hide();
                const ctx = activeDetail.coSuKien && activeDetail.suKien ? `Sự kiện: ${activeDetail.suKien.tenSuKien}` : `Ca: ${activeDetail.tenCa}`;
                openDialog(activeDetail.maGiaiTrinh, 'ManagerVerify', true, '#' + activeDetail.maGiaiTrinh, activeDetail.hoTen, ctx);
            });

            document.getElementById('gtDtlBtnConfirm')?.addEventListener('click', function () {
                if (!activeDetail) return;
                detailModal?.hide();
                const ctx = activeDetail.coSuKien && activeDetail.suKien ? `Sự kiện: ${activeDetail.suKien.tenSuKien}` : `Ca: ${activeDetail.tenCa}`;
                openDialog(activeDetail.maGiaiTrinh, 'HrConfirm', true, '#' + activeDetail.maGiaiTrinh, activeDetail.hoTen, ctx, !!activeDetail.kyLuongDaKhoa);
            });

            document.getElementById('gtDtlBtnReject')?.addEventListener('click', function () {
                if (!activeDetail) return;
                detailModal?.hide();
                const level = activeDetail.coTheXacMinhC1 ? 'ManagerVerify' : 'HrConfirm';
                openDialog(activeDetail.maGiaiTrinh, level, false, '#' + activeDetail.maGiaiTrinh, activeDetail.hoTen, 'Giải trình #' + activeDetail.maGiaiTrinh);
            });

            function showFeedback(message, isSuccess) {
                if (!feedbackBanner || !feedbackText) return;
                feedbackBanner.className = 'att-toast-banner ' + (isSuccess ? 'att-toast-banner--success' : 'att-toast-banner--danger');
                feedbackText.textContent = message;
            }

            function syncTabUI(tabKey) {
                if (filterTab) filterTab.value = tabKey;
                document.querySelectorAll('[data-giai-trinh-tab]').forEach(b => {
                    b.classList.toggle('is-active', b.dataset.giaiTrinhTab === tabKey);
                });
                document.querySelectorAll('[data-gt-kpi-tab]').forEach(c => {
                    c.classList.toggle('is-active', c.dataset.gtKpiTab === tabKey);
                });
                if (containerFilterStatus) {
                    if (tabKey === 'tat-ca') {
                        containerFilterStatus.classList.remove('d-none');
                    } else {
                        containerFilterStatus.classList.add('d-none');
                        const statusSelect = document.getElementById('filterStatus');
                        if (statusSelect) statusSelect.value = '';
                    }
                }
            }

            function syncCountsFromMeta() {
                const meta = tableHost?.querySelector('#giaiTrinhPartialMeta');
                if (!meta) return;

                const choQl = parseInt(meta.dataset.choQuanLy || '0', 10);
                const choHr = parseInt(meta.dataset.choHr || '0', 10);
                const daDuyet = parseInt(meta.dataset.daDuyet || '0', 10);
                const tuChoi = parseInt(meta.dataset.tuChoi || '0', 10);
                const daHuy = parseInt(meta.dataset.daHuy || '0', 10);
                const tong = parseInt(meta.dataset.tong || '0', 10);
                const hoanTat = daDuyet + tuChoi + daHuy;

                const setNum = (id, target) => {
                    const el = document.getElementById(id);
                    if (!el) return;
                    const start = parseInt(el.textContent || '0', 10);
                    if (start !== target) {
                        if (typeof animateCountUp === 'function') animateCountUp(el, start, target, 450);
                        else el.textContent = target;
                    }
                };

                setNum('kpiGtChoQuanLy', choQl);
                setNum('kpiGtChoHr', choHr);
                setNum('kpiGtDaDuyet', daDuyet);
                setNum('kpiGtTuChoiHuy', tuChoi + daHuy);
                setNum('kpiGtTong', tong);

                const elCa = document.getElementById('kpiGtCaThuong');
                const elSk = document.getElementById('kpiGtSuKien');
                if (elCa) elCa.textContent = meta.dataset.caThuong || '0';
                if (elSk) elSk.textContent = meta.dataset.suKien || '0';

                const badgeMap = { 'quan-ly': choQl, 'hr': choHr, 'hoan-tat': hoanTat, 'tat-ca': tong };
                Object.entries(badgeMap).forEach(([key, val]) => {
                    const badge = document.querySelector(`[data-tab-badge="${key}"]`);
                    if (badge) badge.textContent = val;
                });
            }

            function buildParams(page) {
                const params = new URLSearchParams();
                const tab = filterTab?.value;
                const loaiCongViec = document.getElementById('filterLoaiCongViec')?.value;
                const phongBanId = document.getElementById('filterPhongBan')?.value;
                const status = document.getElementById('filterStatus')?.value;
                const keyword = keywordInput?.value?.trim();

                if (tab) { params.set('tab', tab); }
                if (loaiCongViec) { params.set('loaiCongViec', loaiCongViec); }
                if (phongBanId) { params.set('phongBanId', phongBanId); }
                if (status && tab === 'tat-ca') { params.set('trangThai', status); }
                if (keyword) { params.set('keyword', keyword); }
                if (page && page > 1) { params.set('page', page); }
                return params;
            }

            // Hàm tìm kiếm và lọc AJAX: gọi GET /GiaiTrinhChamCong/Index cập nhật bảng danh sách và bộ đếm tab/KPI tại chỗ
            async function reload(page) {
                loadingBar?.classList.remove('d-none');
                tableHost?.classList.add('is-loading');
                const params = buildParams(page);
                const url = '/GiaiTrinhChamCong/Index?' + params.toString();

                try {
                    const response = await fetch(url, { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
                    if (!response.ok) { return; }
                    tableHost.innerHTML = await response.text();
                    syncCountsFromMeta();
                    history.pushState(null, '', params.toString() ? url : '/GiaiTrinhChamCong');
                } catch (err) {
                    console.error('Lỗi nạp bảng giải trình:', err);
                } finally {
                    loadingBar?.classList.add('d-none');
                    tableHost?.classList.remove('is-loading');
                }
            }

            document.querySelectorAll('[data-giai-trinh-tab]').forEach(tabBtn => {
                tabBtn.addEventListener('click', function () {
                    syncTabUI(this.dataset.giaiTrinhTab);
                    reload(1);
                });
            });

            document.querySelectorAll('[data-gt-kpi-tab]').forEach(kpiBtn => {
                kpiBtn.addEventListener('click', function () {
                    syncTabUI(this.dataset.gtKpiTab);
                    reload(1);
                });
            });

            filterForm?.addEventListener('submit', function (event) {
                event.preventDefault();
                reload(1);
            });

            document.getElementById('filterLoaiCongViec')?.addEventListener('change', () => reload(1));
            document.getElementById('filterPhongBan')?.addEventListener('change', () => reload(1));
            document.getElementById('filterStatus')?.addEventListener('change', () => reload(1));

            let kwTimer;
            keywordInput?.addEventListener('input', () => {
                clearTimeout(kwTimer);
                kwTimer = setTimeout(() => reload(1), 350);
            });

            document.querySelector('[data-giai-trinh-reset]')?.addEventListener('click', function () {
                const loaiSelect = document.getElementById('filterLoaiCongViec');
                const pbSelect = document.getElementById('filterPhongBan');
                const statusSelect = document.getElementById('filterStatus');

                if (loaiSelect) loaiSelect.value = '';
                if (pbSelect) pbSelect.value = '';
                if (statusSelect) statusSelect.value = '';
                if (keywordInput) keywordInput.value = '';

                reload(1);
            });

            tableHost?.addEventListener('click', function (event) {
                const pageLink = event.target.closest('[data-giai-trinh-page]');
                if (pageLink) {
                    event.preventDefault();
                    reload(parseInt(pageLink.dataset.giaiTrinhPage, 10) || 1);
                    return;
                }

                const detailBtn = event.target.closest('[data-giai-trinh-detail]');
                if (detailBtn) {
                    openExplanationDetail(detailBtn.dataset.giaiTrinhDetail);
                    return;
                }

                const verifyBtn = event.target.closest('[data-giai-trinh-verify]');
                if (verifyBtn) {
                    openDialog(
                        verifyBtn.dataset.giaiTrinhVerify,
                        'ManagerVerify',
                        true,
                        verifyBtn.dataset.giaiTrinhLabel,
                        verifyBtn.dataset.giaiTrinhStaff,
                        verifyBtn.dataset.giaiTrinhContext
                    );
                    return;
                }

                const confirmBtnEl = event.target.closest('[data-giai-trinh-confirm]');
                if (confirmBtnEl) {
                    const isLocked = confirmBtnEl.dataset.giaiTrinhLocked === 'true';
                    openDialog(
                        confirmBtnEl.dataset.giaiTrinhConfirm,
                        'HrConfirm',
                        true,
                        confirmBtnEl.dataset.giaiTrinhLabel,
                        confirmBtnEl.dataset.giaiTrinhStaff,
                        confirmBtnEl.dataset.giaiTrinhContext,
                        isLocked
                    );
                    return;
                }

                const rejectBtn = event.target.closest('[data-giai-trinh-reject]');
                if (rejectBtn) {
                    const level = rejectBtn.dataset.giaiTrinhLevel || 'ManagerVerify';
                    openDialog(
                        rejectBtn.dataset.giaiTrinhReject,
                        level,
                        false,
                        rejectBtn.dataset.giaiTrinhLabel,
                        rejectBtn.dataset.giaiTrinhStaff || rejectBtn.closest('tr')?.querySelector('.att-person-name')?.textContent || '—',
                        'Giải trình ' + rejectBtn.dataset.giaiTrinhLabel
                    );
                    return;
                }

                if (!event.target.closest('button, a, input, select')) {
                    const row = event.target.closest('[data-giai-trinh-row]');
                    if (row && row.dataset.giaiTrinhRow) {
                        openExplanationDetail(row.dataset.giaiTrinhRow);
                    }
                }
            });

            // Hàm mở hộp thoại xác nhận Cấp 1 (ManagerVerify) hoặc duyệt Cấp 2 (HrConfirm) / từ chối giải trình
            function openDialog(id, action, isApprove, label, staffName, contextInfo, isLocked = false) {
                pending = { id: id, action: action, approve: isApprove };

                modalStaffName.textContent = staffName || '—';
                modalShiftContext.textContent = contextInfo || '—';

                if (action === 'ManagerVerify') {
                    modalBadge.className = 'att-status att-status--warning mb-1';
                    modalBadge.textContent = 'Cấp 1 · Quản lý bộ phận xác minh';

                    if (isApprove) {
                        modalTitle.textContent = 'Xác minh sự việc ' + label;
                        modalBanner.className = 'alert alert-warning border-warning-subtle small mb-3';
                        modalHint.innerHTML = '<i class="bi bi-info-circle me-1"></i>Bạn xác nhận tính trung thực của sự việc tại ca trực hoặc sự kiện. Sau bước này, hồ sơ sẽ chuyển sang <strong>Phòng HR</strong> để thẩm định quy chế và ghi nhận bảng công.';
                        confirmBtn.className = 'btn btn-success rounded-pill px-4 fw-bold';
                        confirmBtn.innerHTML = '<i class="bi bi-check2-circle me-1"></i>Xác minh & Chuyển HR';
                        noteRequiredMark.classList.add('d-none');
                        noteEl.placeholder = 'Ghi chú thêm cho HR hoặc nhân viên (không bắt buộc)...';
                    } else {
                        modalTitle.textContent = 'Từ chối giải trình ' + label;
                        modalBanner.className = 'alert alert-danger border-danger-subtle small mb-3';
                        modalHint.innerHTML = '<i class="bi bi-exclamation-triangle me-1"></i>Hồ sơ sẽ dừng xử lý và thông báo từ chối tới nhân viên. Bắt buộc nêu rõ lý do.';
                        confirmBtn.className = 'btn btn-danger rounded-pill px-4 fw-bold';
                        confirmBtn.innerHTML = '<i class="bi bi-x-lg me-1"></i>Xác nhận từ chối';
                        noteRequiredMark.classList.remove('d-none');
                        noteEl.placeholder = 'Nêu rõ lý do từ chối để nhân viên nắm thông tin...';
                    }
                } else {
                    modalBadge.className = 'att-status att-status--info mb-1';
                    modalBadge.textContent = 'Cấp 2 · Phòng Nhân sự chốt công';

                    if (isApprove) {
                        if (isLocked) {
                            modalTitle.textContent = 'HR Duyệt & Truy lĩnh ' + label;
                            modalBanner.className = 'alert alert-warning border-warning-subtle small mb-3';
                            modalHint.innerHTML = '<i class="bi bi-arrow-repeat me-1"></i><strong>Kỳ lương của ca trực này đã khóa sổ tài chính.</strong> Việc phê duyệt sẽ cập nhật bảng công lịch sử và hệ thống sẽ <strong>tự động tính chênh lệch truy lĩnh</strong> để kết chuyển vào kỳ lương mở tiếp theo.';
                            confirmBtn.className = 'btn btn-warning text-dark rounded-pill px-4 fw-bold';
                            confirmBtn.innerHTML = '<i class="bi bi-arrow-repeat me-1"></i>Duyệt & Kết chuyển truy lĩnh';
                        } else {
                            modalTitle.textContent = 'HR Phê duyệt & Chốt công ' + label;
                            modalBanner.className = 'alert alert-primary border-primary-subtle small mb-3';
                            modalHint.innerHTML = '<i class="bi bi-patch-check me-1"></i>HR xác nhận là bước cuối cùng: hệ thống tự động ghi giờ Check-in / Check-out mới vào bảng chấm công, đồng bộ quyết toán sự kiện (nếu có) và <strong>tự động tính lại phiếu lương nháp</strong> của nhân viên.';
                            confirmBtn.className = 'btn btn-hotel-primary rounded-pill px-4 fw-bold';
                            confirmBtn.innerHTML = '<i class="bi bi-patch-check-fill me-1"></i>Phê duyệt & Ghi công';
                        }
                        noteRequiredMark.classList.add('d-none');
                        noteEl.placeholder = 'Ghi chú kiểm duyệt của HR (không bắt buộc)...';
                    } else {
                        modalTitle.textContent = 'HR Từ chối giải trình ' + label;
                        modalBanner.className = 'alert alert-danger border-danger-subtle small mb-3';
                        modalHint.innerHTML = '<i class="bi bi-shield-x me-1"></i>Hồ sơ không đáp ứng quy chế chấm công của khách sạn. Bắt buộc nêu rõ căn cứ từ chối.';
                        confirmBtn.className = 'btn btn-danger rounded-pill px-4 fw-bold';
                        confirmBtn.innerHTML = '<i class="bi bi-x-lg me-1"></i>Xác nhận từ chối';
                        noteRequiredMark.classList.remove('d-none');
                        noteEl.placeholder = 'Căn cứ quy chế hoặc lý do không phê duyệt...';
                    }
                }

                noteEl.value = '';
                errorEl.classList.add('d-none');
                modal?.show();
            }

            confirmBtn?.addEventListener('click', async function () {
                if (!pending) { return; }

                const noteVal = noteEl.value.trim();
                if (!pending.approve && !noteVal) {
                    errorEl.textContent = 'Vui lòng nhập lý do từ chối để nhân viên nắm được thông tin.';
                    errorEl.classList.remove('d-none');
                    noteEl.focus();
                    return;
                }

                const body = new URLSearchParams();
                body.set('id', pending.id);
                body.set('dongY', pending.approve ? 'true' : 'false');
                body.set('yKien', noteVal);

                confirmBtn.disabled = true;
                try {
                    const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
                    const response = await fetch('/GiaiTrinhChamCong/' + pending.action, {
                        method: 'POST',
                        headers: {
                            'Content-Type': 'application/x-www-form-urlencoded',
                            'RequestVerificationToken': token,
                            'X-Requested-With': 'XMLHttpRequest'
                        },
                        body: body.toString()
                    });

                    const result = await response.json().catch(() => ({ success: false, message: 'Máy chủ trả về dữ liệu không đọc được.' }));

                    if (!response.ok || !result.success) {
                        errorEl.textContent = result.message || 'Không xử lý được giải trình.';
                        errorEl.classList.remove('d-none');
                        return;
                    }

                    modal?.hide();
                    showFeedback(result.message || 'Đã cập nhật giải trình chấm công.', true);
                    reload(1);
                    window.HotelMotion?.refreshSidebarBadges?.();
                } catch (e) {
                    errorEl.textContent = 'Không kết nối được máy chủ: ' + e.message;
                    errorEl.classList.remove('d-none');
                } finally {
                    confirmBtn.disabled = false;
                }
            });
        })();
