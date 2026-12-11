/**
 * PhanCa Calendar Notebook & Agenda Management (5-Star Hotel HRM)
 * Xử lý tương tác Cuốn Lịch Phân Ca 24/7 và Agenda theo phong cách Sự Kiện
 */

(function () {
  'use strict';

  // Khởi tạo và liên kết sự kiện khi DOM sẵn sàng
  document.addEventListener('DOMContentLoaded', function () {
    bindCalendarDayClicks();
    bindMonthNavigation();
    bindViewModeTabs();
  });

  // Chọn ngày trên cuốn lịch và cập nhật Agenda bên phải
  window.selectCalendarDay = function (dateStr) {
    if (!dateStr) return;

    var cell = document.querySelector('.phanca-day-cell[data-date="' + dateStr + '"]');
    if (!cell) return;

    // Nếu click vào ngày thuộc tháng khác, chuyển tháng In-Place
    if (cell.classList.contains('is-other-month')) {
      var parts = dateStr.split('-');
      if (parts.length === 3) {
        var y = parseInt(parts[0], 10);
        var m = parseInt(parts[1], 10);
        loadCalendarMonthInPlace(y, m, dateStr);
        return;
      }
    }

    // Cập nhật trạng thái active trên lưới lịch
    document.querySelectorAll('.phanca-day-cell.is-selected').forEach(function (el) {
      el.classList.remove('is-selected');
    });
    cell.classList.add('is-selected');
    if (window.phancaCalendarData && dateStr !== window.phancaCalendarData.selectedDate) {
      window.phancaWeekContextStale = true;
    }

    // Cập nhật URL qua history.pushState để có thể copy link mà không reload trang
    var currentUrl = new URL(window.location.href);
    currentUrl.searchParams.set('selectedDate', dateStr);
    currentUrl.searchParams.set('viewMode', 'calendar');
    window.history.pushState({ selectedDate: dateStr }, '', currentUrl.toString());

    // Cập nhật Agenda bên phải
    renderAgendaForDate(dateStr);
  };

  var AVATAR_COLORS = ['#1E3A8A', '#D97706', '#059669', '#7C3AED', '#DB2777', '#2563EB', '#0891B2'];

  function getAvatarColor(emp) {
    if (emp && emp.avatarColor && emp.avatarColor.toLowerCase() !== '#1e3a8a') {
      return emp.avatarColor;
    }
    var id = (emp && Number(emp.maNhanVien)) || 0;
    return AVATAR_COLORS[Math.abs(id) % AVATAR_COLORS.length];
  }

  // Render nội dung Agenda cho ngày được chọn từ dữ liệu có sẵn
  function renderAgendaForDate(dateStr) {
    var data = window.phancaCalendarData;
    if (!data || !data.days) return;

    var agendaPanel = document.getElementById('phancaAgendaPanel');
    if (!agendaPanel) return;
    agendaPanel.setAttribute('data-selected-date', dateStr);

    var dateTitle = document.getElementById('agendaDateTitle');
    var dateSubtitle = document.getElementById('agendaDateSubtitle');
    var shiftsContainer = document.getElementById('agendaShiftsContainer');
    var kpiStrip = document.getElementById('agendaShiftSummaryStrip');
    var searchInput = document.getElementById('agendaSearchInput');
    if (searchInput) searchInput.value = '';

    // Kiểm tra ngày quá khứ theo giờ Việt Nam
    var nowVn = new Date(Date.now() + 7 * 3600 * 1000);
    var todayVnStr = nowVn.toISOString().slice(0, 10);
    var isPastDate = dateStr < todayVnStr;

    // Format ngày hiển thị tiếng Việt chuẩn không phụ thuộc múi giờ
    var parts = dateStr.split('-');
    var y = parseInt(parts[0], 10);
    var m = parseInt(parts[1], 10);
    var day = parseInt(parts[2], 10);
    var d = new Date(y, m - 1, day);
    var daysOfWeek = ['Chủ Nhật', 'Thứ Hai', 'Thứ Ba', 'Thứ Tư', 'Thứ Năm', 'Thứ Sáu', 'Thứ Bảy'];
    var dayName = daysOfWeek[d.getDay()];
    var formattedDate = dayName + ', ' + String(day).padStart(2, '0') + '/' + String(m).padStart(2, '0') + '/' + y;

    if (dateTitle) dateTitle.textContent = formattedDate;

    var dayShifts = (data.shifts || []).filter(function (s) { return s.ngayLamViec === dateStr; });
    var totalStaff = dayShifts.length;

    if (dateSubtitle) {
      dateSubtitle.textContent = 'Tổng số: ' + totalStaff + ' lượt nhân sự trực trong ngày';
    }

    // Cập nhật thông tin Âm lịch & Ngày lễ / Nghỉ bù cho ngày đang chọn
    var holidayBanner = document.getElementById('agendaHolidayBanner');
    if (holidayBanner) {
      var dayMeta = (data.days || []).find(function (x) { return x.date === dateStr; });
      if (dayMeta) {
        var bHtml = '';
        if (dayMeta.lunarFullLabel) {
          bHtml += '<div class="small text-muted mt-1"><i class="bi bi-moon-stars me-1"></i>Âm lịch VN: <strong>' + escapeHtml(dayMeta.lunarFullLabel) + '</strong></div>';
        }
        if (dayMeta.holidayName) {
          var isComp = dayMeta.holidayType === 'NGHI_BU_LE';
          var isAdminOnly = dayMeta.holidayScope === 'HANH_CHINH';
          var bCls = isComp ? 'agenda-holiday-banner agenda-holiday-banner-comp' : 'agenda-holiday-banner agenda-holiday-banner-official';
          var scopeDesc = isAdminOnly
            ? 'Chỉ áp dụng khối Ca Hành chính (khối đi ca xoay 24/7 làm việc & tính công ngày thường).'
            : 'Áp dụng toàn khách sạn (nhân sự đi làm hưởng hệ số ngày Lễ 300%).';
          bHtml += '<div class="' + bCls + '">' +
            '<div class="fw-bold">' + (isComp ? '🗓 ' : '🏮 ') + escapeHtml(dayMeta.holidayName) + '</div>' +
            '<div class="mt-1">' + scopeDesc + '</div>' +
            (dayMeta.holidayNote ? '<div class="mt-1 opacity-75" style="font-size:0.74rem;">' + escapeHtml(dayMeta.holidayNote) + '</div>' : '') +
            '</div>';
        }
        holidayBanner.innerHTML = bHtml;
      } else {
        holidayBanner.innerHTML = '';
      }
    }

    // Cập nhật nút Thêm ca & nhãn Quá khứ
    var caList = data.caList || [];
    var addMainShiftBtn = document.getElementById('btnAgendaAddMainShift');
    var pastBadge = document.getElementById('badgeAgendaPastOnly');
    var caMacDinh = (caList.length > 0 && caList[0].maCa) ? caList[0].maCa : 0;
    if (addMainShiftBtn) {
      addMainShiftBtn.setAttribute('onclick', 'openAddShiftModalForDate(\'' + dateStr + '\', ' + caMacDinh + ')');
      addMainShiftBtn.classList.toggle('d-none', isPastDate);
    }
    if (pastBadge) {
      pastBadge.classList.toggle('d-none', !isPastDate);
    }

    if (!shiftsContainer) return;

    var hasSmallShift = caList.some(function (ca) {
      var c = dayShifts.filter(function (s) { return s.maCa === ca.maCa; }).length;
      return c > 0 && c <= 8;
    });
    var firstNonEmptyCa = caList.find(function (ca) {
      return dayShifts.some(function (s) { return s.maCa === ca.maCa; });
    });

    var html = '';
    var kpiHtml = '';
    var isSelectedDate = dateStr === data.selectedDate;
    caList.forEach(function (ca) {
      var empsInCa = dayShifts.filter(function (s) { return s.maCa === ca.maCa; });
      var kind = ca.sacThai || 'morning';
      var dotClass = 'phanca-shift-dot-' + kind;
      var autoExpand = hasSmallShift
        ? (empsInCa.length > 0 && empsInCa.length <= 8)
        : (firstNonEmptyCa && ca.maCa === firstNonEmptyCa.maCa);
      var startCollapsed = isShiftCollapsed(ca.maCa, autoExpand);

      // Kiểm tra đối chiếu định biên (PRD 3.5 — chỉ áp dụng cho 3 ca xoay 24/7)
      var dinhBienList = [];
      var rules = ca.loaiCa === 'HANH_CHINH' ? [] : (data.dinhBienRules || []);
      rules.forEach(function (r) {
        var toiThieu = 0;
        if (isSelectedDate && r.mucNgayTheoCa && (r.mucNgayTheoCa[ca.maCa] !== undefined || r.mucNgayTheoCa[String(ca.maCa)] !== undefined)) {
          toiThieu = r.mucNgayTheoCa[ca.maCa] !== undefined ? r.mucNgayTheoCa[ca.maCa] : r.mucNgayTheoCa[String(ca.maCa)];
        } else if (r.mucNenTheoCa && (r.mucNenTheoCa[ca.maCa] !== undefined || r.mucNenTheoCa[String(ca.maCa)] !== undefined)) {
          toiThieu = r.mucNenTheoCa[ca.maCa] !== undefined ? r.mucNenTheoCa[ca.maCa] : r.mucNenTheoCa[String(ca.maCa)];
        }
        toiThieu = parseInt(toiThieu || '0', 10);

        if (toiThieu > 0) {
          var hienCo = empsInCa.filter(function (e) {
            if (e.trangThai === 'VANG_MAT') return false;
            var matchRole = Number(e.maChucVu) === Number(r.maChucVu);
            var matchDept = !r.maPhongBan || Number(e.maPhongBan) === Number(r.maPhongBan);
            return matchRole && matchDept;
          }).length;
          var conThieu = Math.max(0, toiThieu - hienCo);
          dinhBienList.push({
            tenChucVu: r.tenChucVu,
            tenPhongBan: r.tenPhongBan,
            soNguoiHienCo: hienCo,
            soNguoiToiThieu: toiThieu,
            conThieu: conThieu
          });
        }
      });
      var thieuList = dinhBienList.filter(function (d) { return d.conThieu > 0; });
      var tongConThieu = thieuList.reduce(function (sum, d) { return sum + d.conThieu; }, 0);

      var cleanName = (ca.tenCa || '').split('(')[0].trim();
      var shortName = cleanName.replace(/^Ca\s+/i, '').trim() || cleanName;
      kpiHtml += '<button type="button" class="phanca-agenda-kpi-card" data-kind="' + escapeHtml(kind) + '" onclick="focusAgendaShiftCard(' + ca.maCa + ')" title="' + escapeHtml(ca.tenCa) + ': ' + empsInCa.length + ' nhân sự' + (tongConThieu > 0 ? ' (Thiếu ' + tongConThieu + ')' : '') + '">';
      kpiHtml += '  <span class="phanca-agenda-kpi-name">' + escapeHtml(shortName) + '</span>';
      kpiHtml += '  <span class="phanca-agenda-kpi-val"><span>' + empsInCa.length + '</span>' + (tongConThieu > 0 ? '<span class="phanca-agenda-kpi-short">-' + tongConThieu + '</span>' : '') + '</span>';
      kpiHtml += '</button>';

      var timeStr = (ca.gioBatDau && ca.gioKetThuc) ? (ca.gioBatDau + '–' + ca.gioKetThuc) : '';
      html += '<div class="phanca-agenda-shift-card' + (startCollapsed ? ' is-collapsed' : '') + '" data-ma-ca="' + ca.maCa + '">';
      html += '  <div class="phanca-agenda-shift-header" role="button" tabindex="0" aria-expanded="' + (startCollapsed ? 'false' : 'true') + '" onclick="toggleAgendaShiftCard(this)" onkeydown="if(event.key===\'Enter\'||event.key===\' \'){event.preventDefault();toggleAgendaShiftCard(this);}" title="Bấm vào thanh để thu gọn hoặc mở rộng nhóm ca">';
      html += '    <div class="phanca-agenda-shift-title">';
      html += '      <span class="' + dotClass + '"></span>';
      html += '      <span>' + escapeHtml(ca.tenCa) + '</span>';
      if (timeStr) html += '      <span class="phanca-agenda-shift-time">' + escapeHtml(timeStr) + '</span>';
      html += '      <span class="badge bg-light text-dark border ms-1" style="font-size:10px;">' + empsInCa.length + ' NV</span>';
      if (tongConThieu > 0) {
        html += '      <span class="badge bg-danger ms-1" style="font-size:10px;" title="Thiếu ' + tongConThieu + ' người so với định biên tối thiểu">';
        html += '        <i class="bi bi-exclamation-triangle-fill me-1"></i>Thiếu ' + tongConThieu;
        html += '      </span>';
      }
      html += '    </div>';
      html += '    <div class="phanca-agenda-shift-actions">';
      if (!isPastDate) {
        html += '      <button type="button" class="phanca-btn-add-to-shift" onclick="event.stopPropagation(); openAddShiftModalForDate(\'' + dateStr + '\', ' + ca.maCa + ')">';
        html += '        <i class="bi bi-plus-lg me-1"></i>Thêm NV';
        html += '      </button>';
      }
      html += '      <i class="bi bi-chevron-down phanca-agenda-chevron" aria-hidden="true"></i>';
      html += '    </div>';
      html += '  </div>';

      html += '  <div class="phanca-agenda-emp-list">';
      if (thieuList.length > 0) {
        html += '    <div class="phanca-dinh-bien-warning">';
        html += '      <i class="bi bi-shield-exclamation"></i>';
        html += '      <span>';
        html += '        Thiếu định biên: ';
        thieuList.forEach(function (d) {
          var deptSuffix = d.tenPhongBan ? (' · ' + escapeHtml(d.tenPhongBan)) : '';
          html += '<span class="phanca-dinh-bien-item">' + escapeHtml(d.tenChucVu) + deptSuffix + ' ' + d.soNguoiHienCo + '/' + d.soNguoiToiThieu + '</span> ';
        });
        html += '      </span>';
        html += '    </div>';
      }
      if (empsInCa.length === 0) {
        html += '    <div class="phanca-agenda-empty-shift">Chưa có nhân sự được phân ca này.</div>';
      } else {
        empsInCa.forEach(function (emp) {
          var hasActiveContract = emp.hasActiveContract !== false;
          var itemClass = 'phanca-agenda-emp-item' + (!hasActiveContract ? ' has-issue' : '');
          var nameTokens = (emp.hoTen || 'N').trim().split(/\s+/);
          var initial = (nameTokens[nameTokens.length - 1] || 'N').charAt(0).toUpperCase();
          var safeNameAttr = ((emp.hoTen || '') + ' ' + (emp.tenChucVu || '') + ' ' + (emp.tenPhongBan || '')).toLowerCase();
          var avatarBg = getAvatarColor(emp);

          html += '    <div class="' + itemClass + '" id="agenda-item-' + emp.maPhanCa + '" data-agenda-emp-name="' + escapeHtml(safeNameAttr) + '">';
          html += '      <div class="phanca-agenda-emp-info" style="cursor:pointer;" onclick="viewEmployeeSchedule(' + emp.maNhanVien + ', \'' + escapeJs(emp.hoTen || '') + '\', \'' + escapeJs(emp.tenPhongBan || '') + '\', \'' + escapeJs(emp.tenChucVu || '') + '\', \'' + escapeJs(avatarBg) + '\')" title="Bấm xem nhật ký chấm công & lịch ca">';
          html += '        <div class="phanca-agenda-avatar" style="background-color:' + avatarBg + ';">';
          html += '          ' + escapeHtml(initial);
          html += '        </div>';
          html += '        <div>';
          html += '          <div class="phanca-agenda-emp-name">';
          html += '            ' + escapeHtml(emp.hoTen || 'Nhân viên');
          if (!hasActiveContract) {
            html += '            <span class="badge bg-danger ms-1" style="font-size:9px;" title="' + escapeHtml(emp.disabledReason || 'Hết hạn hợp đồng') + '">Hết hạn HĐ</span>';
          }
          html += '          </div>';
          html += '          <div class="phanca-agenda-emp-role">' + escapeHtml(emp.tenChucVu || '') + ' · ' + escapeHtml(emp.tenPhongBan || '') + '</div>';
          html += '        </div>';
          html += '      </div>';
          if (!isPastDate) {
            html += '      <button type="button" class="phanca-agenda-btn-remove" title="Hủy ca trực của nhân viên này" onclick="removeShiftFromAgenda(' + emp.maPhanCa + ', ' + emp.maNhanVien + ', \'' + dateStr + '\')">';
            html += '        <i class="bi bi-x-lg"></i>';
            html += '      </button>';
          }
          html += '    </div>';
        });
      }
      html += '  </div>';
      html += '</div>';
    });

    if (kpiStrip) kpiStrip.innerHTML = kpiHtml;
    shiftsContainer.innerHTML = html;
    syncAgendaToggleAllButton();
  }

  // Ghi nhớ ca nào người dùng đã tự thu gọn / mở rộng
  var agendaCollapseState = {};

  function isShiftCollapsed(maCa, defaultExpanded) {
    var saved = agendaCollapseState[maCa];
    return saved === undefined ? !defaultExpanded : saved;
  }

  function syncAgendaToggleAllButton() {
    var btn = document.getElementById('btnAgendaToggleAll');
    if (!btn) return;
    var cards = document.querySelectorAll('#agendaShiftsContainer .phanca-agenda-shift-card');
    var allExpanded = cards.length > 0 && Array.from(cards).every(function (c) { return !c.classList.contains('is-collapsed'); });
    btn.innerHTML = allExpanded
      ? '<i class="bi bi-arrows-collapse me-1"></i>Thu gọn'
      : '<i class="bi bi-arrows-expand me-1"></i>Mở tất cả';
  }

  window.toggleAllAgendaShifts = function () {
    var cards = document.querySelectorAll('#agendaShiftsContainer .phanca-agenda-shift-card');
    var allExpanded = cards.length > 0 && Array.from(cards).every(function (c) { return !c.classList.contains('is-collapsed'); });
    var targetCollapsed = allExpanded;
    cards.forEach(function (card) {
      card.classList.toggle('is-collapsed', targetCollapsed);
      var maCa = card.getAttribute('data-ma-ca');
      if (maCa) agendaCollapseState[maCa] = targetCollapsed;
      var header = card.querySelector('.phanca-agenda-shift-header');
      if (header) header.setAttribute('aria-expanded', targetCollapsed ? 'false' : 'true');
    });
    syncAgendaToggleAllButton();
  };

  window.focusAgendaShiftCard = function (maCa) {
    var card = document.querySelector('#agendaShiftsContainer .phanca-agenda-shift-card[data-ma-ca="' + maCa + '"]');
    if (!card) return;
    if (card.classList.contains('is-collapsed')) {
      window.toggleAgendaShiftCard(card.querySelector('.phanca-agenda-shift-header'));
    }
    card.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  };

  window.filterAgendaEmployees = function (query) {
    var q = (query || '').trim().toLowerCase();
    var cards = document.querySelectorAll('#agendaShiftsContainer .phanca-agenda-shift-card');
    cards.forEach(function (card) {
      var items = card.querySelectorAll('.phanca-agenda-emp-item');
      var matchedCount = 0;
      items.forEach(function (item) {
        var hay = item.getAttribute('data-agenda-emp-name') || item.textContent.toLowerCase();
        var match = !q || hay.includes(q);
        item.classList.toggle('d-none', !match);
        if (match) matchedCount++;
      });
      if (q && matchedCount > 0 && card.classList.contains('is-collapsed')) {
        card.classList.remove('is-collapsed');
      }
    });
  };

  window.stepAgendaDate = function (deltaDays) {
    var panel = document.getElementById('phancaAgendaPanel');
    var current = panel?.getAttribute('data-selected-date') || (window.phancaCalendarData && window.phancaCalendarData.selectedDate);
    if (!current) return;
    var p = current.split('-').map(Number);
    var dt = new Date(Date.UTC(p[0], p[1] - 1, p[2] + deltaDays));
    var nextStr = dt.toISOString().slice(0, 10);
    if (document.querySelector('.phanca-day-cell[data-date="' + nextStr + '"]')) {
      window.selectCalendarDay(nextStr);
    } else {
      loadCalendarMonthInPlace(dt.getUTCFullYear(), dt.getUTCMonth() + 1, nextStr);
    }
  };

  window.openMatrixForAgendaDate = function () {
    var panel = document.getElementById('phancaAgendaPanel');
    var dateStr = panel?.getAttribute('data-selected-date') || (window.phancaCalendarData && window.phancaCalendarData.selectedDate);
    if (dateStr && typeof window.selectMatrixWeek === 'function') {
      localStorage.setItem('overtime_phanca_active_tab', 'matrix');
      var parts = dateStr.split('-').map(Number);
      navigateSchedule(parts[0], parts[1], dateStr, 'matrix');
    } else if (typeof window.switchCalendarViewTab === 'function') {
      window.switchCalendarViewTab('matrix');
    }
  };

  // Thu gọn / mở rộng một nhóm ca trong nhật ký. Chỉ ẩn hiện danh sách nhân sự
  // ngay tại thẻ đó (in-place), không nạp lại trang, không mất ngữ cảnh cuộn.
  window.toggleAgendaShiftCard = function (trigger) {
    if (!trigger) return;
    var card = trigger.closest('.phanca-agenda-shift-card');
    if (!card) return;

    var collapsed = card.classList.toggle('is-collapsed');
    var maCa = card.getAttribute('data-ma-ca');
    if (maCa) agendaCollapseState[maCa] = collapsed;

    var header = card.querySelector('.phanca-agenda-shift-header');
    if (header) {
      header.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
    }
    syncAgendaToggleAllButton();
  };

  // Gán sự kiện click vào các ô ngày trên lịch
  function bindCalendarDayClicks() {
    document.querySelectorAll('.phanca-day-cell').forEach(function (cell) {
      cell.addEventListener('click', function () {
        var dateStr = cell.getAttribute('data-date');
        if (dateStr) {
          selectCalendarDay(dateStr);
        }
      });
    });
  }

  // Nạp tháng In-Place không làm tải lại trang
  window.loadCalendarMonthInPlace = function (year, month, selectedDate) {
    var activeTab = localStorage.getItem('overtime_phanca_active_tab') || 'calendar';
    // Matrix data and its editing handlers are rendered for one week. Reload the
    // complete page for non-calendar views so they cannot retain a previous week.
    if (activeTab !== 'calendar') {
      navigateSchedule(year, month, selectedDate, activeTab);
      return;
    }
    var overlay = document.getElementById('workspaceLoadingOverlay');
    if (overlay) overlay.classList.remove('d-none');

    // Tháng mới do server render lại nhật ký ở trạng thái mặc định (chỉ mở Ca Sáng),
    // nên xóa trạng thái thu/mở đã nhớ để hai bên không lệch nhau.
    agendaCollapseState = {};

    var url = '/PhanCa?year=' + year + '&month=' + month;
    if (selectedDate) url += '&selectedDate=' + selectedDate;
    url += '&viewMode=calendar';

    fetch(url, { headers: { 'X-Requested-With': 'XMLHttpRequest' } })
      .then(function (res) { return res.text(); })
      .then(function (html) {
        var parser = new DOMParser();
        var doc = parser.parseFromString(html, 'text/html');

        var newSchedule = doc.getElementById('scheduleContentWrapper');
        var curSchedule = document.getElementById('scheduleContentWrapper');

        if (newSchedule && curSchedule) {
          curSchedule.innerHTML = newSchedule.innerHTML;
          // Other scripts still hold the week data rendered with the full page.
          window.phancaWeekContextStale = true;
        }
        var newWeekFilter = doc.getElementById('matrixWeekFilter');
        var currentWeekFilter = document.getElementById('matrixWeekFilter');
        if (newWeekFilter && currentWeekFilter) currentWeekFilter.replaceWith(newWeekFilter);

        // Cập nhật script data
        var newScript = doc.getElementById('phancaCalendarDataScript');
        if (newScript) {
          eval(newScript.textContent);
        }

        // Đồng bộ thanh công cụ nằm NGOÀI vùng nạp cục bộ (nhãn tháng + mũi tên trước/sau),
        // nếu không thanh công cụ vẫn chỉ Tháng 10 trong khi cuốn lịch đã sang Tháng 11.
        syncMonthToolbar(year, month);

        window.history.pushState({ year: year, month: month }, '', url);
        bindCalendarDayClicks();
      })
      .catch(function () {
        window.location.href = url;
      })
      .finally(function () {
        if (overlay) overlay.classList.add('d-none');
      });
  };

  function navigateSchedule(year, month, selectedDate, mode) {
    var url = new URL('/PhanCa', window.location.origin);
    url.searchParams.set('year', String(year));
    url.searchParams.set('month', String(month));
    if (selectedDate) url.searchParams.set('selectedDate', selectedDate);
    url.searchParams.set('viewMode', mode);
    var department = document.getElementById('filterPhongBan')?.value;
    var shift = document.getElementById('filterCa')?.value;
    if (department) url.searchParams.set('phongBanId', department);
    if (shift) url.searchParams.set('caId', shift);
    window.location.assign(url.toString());
  }

  window.selectMatrixWeek = function (dateStr) {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(dateStr)) return;
    var data = window.phancaCalendarData;
    if (!data) return;
    localStorage.setItem('overtime_phanca_active_tab', 'matrix');
    navigateSchedule(data.year, data.month, dateStr, 'matrix');
  };

  // Thanh công cụ tháng nằm ngoài #scheduleContentWrapper nên không tự cập nhật khi nạp cục bộ.
  // Hàm này giữ nhãn tháng và mũi tên trước/sau khớp với tháng vừa nạp.
  function syncMonthToolbar(year, month) {
    var label = document.getElementById('calMonthLabel');
    if (label) label.textContent = 'Tháng ' + month + ' / ' + year;

    var prev = new Date(year, month - 2, 1);
    var next = new Date(year, month, 1);

    var prevBtn = document.getElementById('btnCalPrevMonth');
    if (prevBtn) {
      prevBtn.setAttribute('data-year', String(prev.getFullYear()));
      prevBtn.setAttribute('data-month', String(prev.getMonth() + 1));
    }

    var nextBtn = document.getElementById('btnCalNextMonth');
    if (nextBtn) {
      nextBtn.setAttribute('data-year', String(next.getFullYear()));
      nextBtn.setAttribute('data-month', String(next.getMonth() + 1));
    }
  }

  // Điều hướng tháng
  function bindMonthNavigation() {
    var prevBtn = document.getElementById('btnCalPrevMonth');
    var nextBtn = document.getElementById('btnCalNextMonth');
    var todayBtn = document.getElementById('btnCalToday');

    if (prevBtn) {
      prevBtn.addEventListener('click', function (e) {
        e.preventDefault();
        var y = parseInt(prevBtn.getAttribute('data-year'), 10);
        var m = parseInt(prevBtn.getAttribute('data-month'), 10);
        loadCalendarMonthInPlace(y, m);
      });
    }

    if (nextBtn) {
      nextBtn.addEventListener('click', function (e) {
        e.preventDefault();
        var y = parseInt(nextBtn.getAttribute('data-year'), 10);
        var m = parseInt(nextBtn.getAttribute('data-month'), 10);
        loadCalendarMonthInPlace(y, m);
      });
    }

    if (todayBtn) {
      todayBtn.addEventListener('click', function (e) {
        e.preventDefault();
        var today = new Date();
        var todayStr = today.toISOString().split('T')[0];
        loadCalendarMonthInPlace(today.getFullYear(), today.getMonth() + 1, todayStr);
      });
    }
  }

  // Chuyển đổi tab chế độ xem (Cuốn Lịch | Ma Trận | Danh Sách | Nhu Cầu Sự Kiện)
  function bindViewModeTabs() {
    window.switchCalendarViewTab = function (mode) {
      if (mode !== 'calendar' && window.phancaWeekContextStale && window.phancaCalendarData) {
        localStorage.setItem('overtime_phanca_active_tab', mode);
        var selectedDate = new URL(window.location.href).searchParams.get('selectedDate') || window.phancaCalendarData.selectedDate;
        navigateSchedule(window.phancaCalendarData.year, window.phancaCalendarData.month, selectedDate, mode);
        return;
      }
      var calendarContainer = document.getElementById('viewCalendarContainer');
      var matrixContainer = document.getElementById('viewMatrixContainer');
      var listContainer = document.getElementById('viewListContainer');
      var eventDemandContainer = document.getElementById('viewEventDemandContainer');

      var tabCalendar = document.getElementById('tabViewCalendar');
      var tabMatrix = document.getElementById('tabViewMatrix');
      var tabList = document.getElementById('tabViewList');
      var tabEventDemand = document.getElementById('tabViewEventDemand');

      [tabCalendar, tabMatrix, tabList, tabEventDemand].forEach(function (tab) {
        if (tab) tab.classList.remove('active');
      });

      if (calendarContainer) calendarContainer.classList.add('d-none');
      if (matrixContainer) matrixContainer.classList.add('d-none');
      if (listContainer) listContainer.classList.add('d-none');
      if (eventDemandContainer) eventDemandContainer.classList.add('d-none');
      var weekFilter = document.getElementById('matrixWeekFilter');
      if (weekFilter) {
        weekFilter.classList.toggle('d-none', mode !== 'matrix');
        weekFilter.classList.toggle('d-flex', mode === 'matrix');
      }
      var paletteWrap = document.getElementById('quickShiftPaletteWrap');
      if (paletteWrap) {
        var showPalette = mode === 'matrix' || mode === 'calendar';
        paletteWrap.classList.toggle('d-none', !showPalette);
        paletteWrap.classList.toggle('d-flex', showPalette);
      }

      if (mode === 'matrix') {
        if (matrixContainer) matrixContainer.classList.remove('d-none');
        if (tabMatrix) tabMatrix.classList.add('active');
      } else if (mode === 'list') {
        if (listContainer) listContainer.classList.remove('d-none');
        if (tabList) tabList.classList.add('active');
      } else if (mode === 'eventDemand') {
        if (eventDemandContainer) eventDemandContainer.classList.remove('d-none');
        if (tabEventDemand) tabEventDemand.classList.add('active');
      } else {
        if (calendarContainer) calendarContainer.classList.remove('d-none');
        if (tabCalendar) tabCalendar.classList.add('active');
      }

      localStorage.setItem('overtime_phanca_active_tab', mode);
      localStorage.setItem('overtime_phanca_view_mode', mode);
      var currentUrl = new URL(window.location.href);
      currentUrl.searchParams.set('viewMode', mode);
      window.history.replaceState(window.history.state, '', currentUrl.toString());
    };

    var savedTab = localStorage.getItem('overtime_phanca_active_tab') || 'calendar';
    if (savedTab === 'eventDemand' && !document.getElementById('tabViewEventDemand')) {
      savedTab = 'calendar';
    }
    if (savedTab !== 'calendar') {
      window.switchCalendarViewTab(savedTab);
    }
  }

  // Làm mới chip lịch tháng & Agenda khi Ma Trận vừa thay đổi ca nhanh
  window.phancaRefreshCalendarForDate = function (dateStr) {
    if (!dateStr) return;
    updateCalendarCellBadge(dateStr);
    if (window.phancaCalendarData && window.phancaCalendarData.selectedDate === dateStr) {
      renderAgendaForDate(dateStr);
    }
  };

  // Xóa ca trực trực tiếp trên Agenda (1 chạm mượt mà, chỉ hiện modal lý do nếu ca gắn sự kiện)
  window.removeShiftFromAgenda = function (maPhanCa, maNhanVien, ngayLamViec, providedReason) {
    var changeReason = typeof providedReason === 'string' ? providedReason.trim() : '';

    fetch('/PhanCa/QuickAssignAjax', {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'X-Requested-With': 'XMLHttpRequest',
        'RequestVerificationToken': document.querySelector('input[name="__RequestVerificationToken"]')?.value || ''
      },
      body: JSON.stringify({ maNhanVien: maNhanVien, ngayLamViec: ngayLamViec, maCa: 0, changeReason: changeReason })
    })
      .then(function (res) { return res.json(); })
      .then(function (res) {
        if (res.success) {
          // Xóa khỏi danh sách shifts trong memory
          if (window.phancaCalendarData && window.phancaCalendarData.shifts) {
            window.phancaCalendarData.shifts = window.phancaCalendarData.shifts.filter(function (s) {
              return !(s.maNhanVien === maNhanVien && s.ngayLamViec === ngayLamViec) && s.maPhanCa !== maPhanCa;
            });
          }

          // Đồng bộ ô tương ứng trên Ma Trận Tuần nếu có trong DOM
          var cellId = 'cell-' + maNhanVien + '-' + String(ngayLamViec || '').replace(/-/g, '');
          var matrixCell = document.getElementById(cellId);
          if (matrixCell) {
            matrixCell.innerHTML =
              '<button type="button" class="btn-quick-slot" onclick="event.stopPropagation(); handleCellClick(event, ' + maNhanVien + ', \'' + ngayLamViec + '\', \'NV #' + maNhanVien + '\', \'' + cellId + '\')" title="Bấm để gán ca nhanh">' +
              '<i class="bi bi-plus-lg"></i></button>';
          }

          // Cập nhật lại Agenda & chip trên ô lịch
          renderAgendaForDate(ngayLamViec);
          updateCalendarCellBadge(ngayLamViec);

          // Cập nhật live banner định biên tuần, cột ngày & modal công bố
          if (res.staffingSnapshot && typeof window.applyLiveStaffingSnapshot === 'function') {
            window.applyLiveStaffingSnapshot(res.staffingSnapshot);
          }

          if (typeof showQuickToast === 'function') {
            showQuickToast(res.staffingWarning ? res.staffingWarning : '✓ Đã hủy ca trực thành công.');
          }
        } else if (res.requiresReason && typeof window.openShiftChangeReasonModal === 'function') {
          window.openShiftChangeReasonModal(res.message, function (reason) {
            window.removeShiftFromAgenda(maPhanCa, maNhanVien, ngayLamViec, reason);
          });
        } else if (typeof showQuickToast === 'function') {
          showQuickToast('⚠️ ' + (res.message || 'Không thể hủy ca trực.'));
        } else {
          alert(res.message || 'Không thể hủy ca trực.');
        }
      })
      .catch(function () {
        if (typeof showQuickToast === 'function') {
          showQuickToast('⚠️ Có lỗi kết nối xảy ra khi hủy ca trực.');
        } else {
          alert('Có lỗi xảy ra khi hủy ca trực.');
        }
      });
  };

  // Mở modal thêm nhân viên vào ca
  window.openAddShiftModalForDate = function (dateStr, maCa) {
    if (typeof openQuickAssignModal === 'function') {
      openQuickAssignModal(null, dateStr, maCa);
    } else {
      var modalEl = document.getElementById('modalCreatePhanCa');
      if (modalEl) {
        var modal = bootstrap.Modal.getInstance(modalEl) || new bootstrap.Modal(modalEl);
        var inputDate = document.getElementById('inputNgayLamViecModal');
        var inputCa = document.getElementById('inputMaCaModal');
        if (inputDate) inputDate.value = dateStr;
        if (inputCa) inputCa.value = maCa;
        modal.show();
      }
    }
  };

  function updateCalendarCellBadge(dateStr) {
    var cell = document.querySelector('.phanca-day-cell[data-date="' + dateStr + '"]');
    if (!cell || !window.phancaCalendarData) return;

    var dayShifts = (window.phancaCalendarData.shifts || []).filter(function (s) { return s.ngayLamViec === dateStr; });
    var header = cell.querySelector('.phanca-day-header');
    var totalBadge = cell.querySelector('.phanca-day-badge-total');
    if (dayShifts.length > 0) {
      if (!totalBadge && header) {
        totalBadge = document.createElement('span');
        totalBadge.className = 'phanca-day-badge-total';
        header.appendChild(totalBadge);
      }
      if (totalBadge) totalBadge.textContent = String(dayShifts.length);
    } else if (totalBadge) {
      totalBadge.remove();
    }

    var chipsWrap = cell.querySelector('.phanca-day-chips');
    if (chipsWrap && window.phancaCalendarData.caList) {
      var chipsHtml = '';
      window.phancaCalendarData.caList.forEach(function (ca) {
        var count = dayShifts.filter(function (s) { return s.maCa === ca.maCa; }).length;
        if (count <= 0) return;
        var cleanName = (ca.tenCa || '').split('(')[0].trim();
        var shortName = cleanName.replace(/^Ca\s+/i, '').trim() || cleanName;
        var kind = ca.sacThai || 'morning';
        chipsHtml += '<div class="phanca-mini-chip phanca-mini-chip-' + escapeHtml(kind) + '" title="' + escapeHtml(ca.tenCa) + ': ' + count + ' lượt">' +
          '<span class="phanca-mini-chip-label">' + escapeHtml(shortName) + '</span>' +
          '<span class="phanca-mini-chip-count">' + count + '</span></div>';
      });
      chipsWrap.innerHTML = chipsHtml;
    }
  }

  function escapeJs(text) {
    if (!text) return '';
    return String(text).replace(/\\/g, '\\\\').replace(/'/g, "\\'").replace(/\n/g, ' ');
  }

  function escapeHtml(text) {
    if (!text) return '';
    return text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&#039;');
  }

})();
