/*
 * ═══════════════════════════════════════════════════════════════════════════
 *  PHÂN HỆ BÁO CÁO & THỐNG KÊ QUẢN TRỊ (TSK-24) — The OverTime Hotel
 * ═══════════════════════════════════════════════════════════════════════════
 *
 *  Module này giữ đúng quy tắc "Zero Full-Page Reload for In-Page State Changes"
 *  (rules/coding-style.md mục 4):
 *
 *   • Đổi KỲ / PHÒNG BAN -> fetch AJAX, chỉ hoán đổi vùng [data-baocao-board].
 *                           Thanh tiêu đề, bộ lọc và thanh tab đứng yên.
 *   • Đổi TAB            -> không gọi mạng. Cả sáu khối đã render sẵn trong DOM,
 *                           JS chỉ ẩn/hiện và dựng biểu đồ của khối vừa lộ ra,
 *                           nên chuyển tab là tức thì.
 *   • Cả hai đường đều cập nhật history.pushState để URL dán được cho đồng nghiệp.
 *
 *  Dữ liệu biểu đồ đi kèm HTML trong một thẻ <script type="application/json">,
 *  nên sau mỗi lần hoán đổi không phát sinh thêm request nào.
 */
(function () {
  "use strict";

  var root = document.querySelector("[data-baocao-root]");
  if (!root) return;

  var boardHost = root.querySelector("[data-baocao-board-host]");
  var filterForm = root.querySelector("[data-baocao-filter]");
  var tabsNav = root.querySelector("[data-baocao-tabs]");
  var tabInput = root.querySelector("[data-baocao-tab-input]");
  var loadingBar = root.querySelector("[data-baocao-loading]");
  var kySelect = root.querySelector("[data-baocao-ky]");
  var monthField = root.querySelector("[data-baocao-month-field]");
  var quarterField = root.querySelector("[data-baocao-quarter-field]");

  if (!boardHost) return;

  var VALID_TABS = ["bien-dong", "co-cau", "hoc-van", "quy-luong", "chuyen-can", "su-kien"];
  var STORAGE_KEY = "overtime.baocao.tab";
  var MONEY_DIVISOR = 1000000;

  // Nhớ tab đang xem giữa các lần quay lại (rules/coding-style.md mục 4).
  // Bọc try/catch vì chế độ riêng tư của một số trình duyệt ném lỗi khi đọc
  // localStorage — không được để việc đó làm sập cả trang báo cáo.
  function readStoredTab() {
    try {
      return window.localStorage.getItem(STORAGE_KEY) || "";
    } catch (error) {
      console.warn("[BaoCao] Không đọc được localStorage:", error);
      return "";
    }
  }

  function writeStoredTab(value) {
    try {
      window.localStorage.setItem(STORAGE_KEY, value);
    } catch (error) {
      console.warn("[BaoCao] Không ghi được localStorage:", error);
    }
  }

  function normalizeTab(value) {
    var key = String(value || "").trim().toLowerCase();
    return VALID_TABS.indexOf(key) >= 0 ? key : "";
  }

  function availableTabs() {
    if (!tabsNav) return [];
    return Array.prototype.map.call(
      tabsNav.querySelectorAll("[data-baocao-tab]"),
      function (button) {
        return button.getAttribute("data-baocao-tab");
      }
    );
  }

  function url(attribute, element) {
    var value = element.getAttribute(attribute) || window.location.pathname;
    return new URL(value, window.location.origin);
  }

  // ── Trạng thái của module ────────────────────────────────────────────────
  var activeTab = "bien-dong";
  var chartData = {};
  var chartInstances = new Map();
  var focusedItems = {}; // chartKey -> Array<{ key, label, dataset }>
  var activeAbort = null;

  function getFocusedList(chartKey) {
    var list = focusedItems[chartKey];
    return Array.isArray(list) ? list : [];
  }

  function syncFocusUi(chartKey) {
    var list = getFocusedList(chartKey);
    var selectedKeys = {};
    list.forEach(function (entry) { selectedKeys[entry.key] = true; });

    boardHost.querySelectorAll('[data-focus-chart="' + chartKey + '"]').forEach(function (row) {
      var isSelected = !!selectedKeys[row.getAttribute("data-focus-key")];
      row.classList.toggle("is-selected", isSelected);
      var link = row.querySelector(".baocao-row-chart-link");
      if (link) link.textContent = isSelected ? "✓ Đang chọn" : "Chọn xem biểu đồ";
    });

    var sub = boardHost.querySelector('[data-focus-subtitle="' + chartKey + '"]');
    if (sub) {
      if (list.length === 0) {
        sub.textContent = sub.getAttribute("data-default-subtitle") || "";
      } else if (list.length === 1) {
        sub.textContent = "Đang xem: " + list[0].label;
      } else if (list.length <= 3) {
        sub.textContent = "Đang so sánh (" + list.length + "): " + list.map(function (x) { return x.label; }).join(", ");
      } else {
        sub.textContent = "Đang so sánh " + list.length + " mục đã chọn";
      }
    }

    var resetBtn = boardHost.querySelector('[data-focus-reset="' + chartKey + '"]');
    if (resetBtn) {
      resetBtn.hidden = list.length === 0;
    }
  }

  function toggleChartFocus(chartKey, key, label, dataset) {
    if (!chartKey || !key) return;
    var list = getFocusedList(chartKey).slice();
    var existingIdx = -1;
    for (var i = 0; i < list.length; i++) {
      if (list[i].key === key) {
        existingIdx = i;
        break;
      }
    }
    if (existingIdx >= 0) {
      list.splice(existingIdx, 1);
    } else {
      list.push({ key: key, label: label || key, dataset: dataset || {} });
    }
    if (list.length === 0) {
      delete focusedItems[chartKey];
    } else {
      focusedItems[chartKey] = list;
    }
    syncFocusUi(chartKey);
    renderCharts();
  }

  function clearChartFocus(chartKey) {
    if (!chartKey || !focusedItems[chartKey]) return;
    delete focusedItems[chartKey];
    syncFocusUi(chartKey);
    renderCharts();
  }

  // Biểu đồ cột nhóm dùng chung khi người dùng chọn nhiều dòng để so sánh.
  function groupedCompareBarOption(labels, seriesList, options) {
    var config = options || {};
    var labelWidth = labels.length > 5 ? 72 : (labels.length > 3 ? 96 : 140);
    return {
      grid: { left: 10, right: 16, top: 28, bottom: 44, containLabel: true },
      tooltip: {
        trigger: "axis",
        axisPointer: { type: "shadow" },
        confine: true,
        valueFormatter: config.valueFormatter || undefined
      },
      legend: legend(),
      xAxis: {
        type: "category",
        data: labels,
        axisTick: { show: false },
        axisLine: { lineStyle: { color: "#e2e8f0" } },
        axisLabel: {
          color: "#475569",
          fontSize: 11,
          fontWeight: 600,
          interval: 0,
          rotate: 0,
          width: labelWidth,
          overflow: "truncate",
          ellipsis: "…"
        }
      },
      yAxis: {
        type: "value",
        name: config.yName || "",
        nameTextStyle: { color: "#94a3b8", fontSize: 11 },
        axisLabel: {
          color: "#64748b",
          formatter: config.money ? moneyAxisLabel : "{value}"
        },
        splitLine: { lineStyle: { color: "#f1f5f9", type: "dashed" } }
      },
      series: seriesList.map(function (s) {
        return {
          name: s.name,
          type: "bar",
          barMaxWidth: labels.length === 1 ? 36 : 22,
          itemStyle: { color: s.color, borderRadius: [8, 8, 0, 0] },
          data: s.data
        };
      })
    };
  }

  // ═══════════════════════════════════════════════════════════════════════
  //  DỰNG BIỂU ĐỒ
  // ═══════════════════════════════════════════════════════════════════════

  // Đọc thẳng token màu từ :root để biểu đồ không lệch tông với phần còn lại
  // của giao diện khi bảng màu đổi (xem khối :root của site.css).
  function cssVar(name, fallback) {
    var value = getComputedStyle(document.documentElement).getPropertyValue(name);
    value = String(value || "").trim();
    return value || fallback;
  }

  var COLORS = {
    royal: cssVar("--hotel-royal", "#1e3a8a"),
    gold: cssVar("--hotel-gold", "#d4af37"),
    up: "#15803d",
    down: "#b91c1c",
    muted: "#94a3b8"
  };

  var PIE_PALETTE = [
    COLORS.royal, COLORS.gold, "#0ea5e9", "#14b8a6",
    "#8b5cf6", "#f97316", "#ec4899", "#64748b"
  ];

  function vnNumber(value) {
    var number = Number(value) || 0;
    return number.toLocaleString("vi-VN");
  }

  function millions(value) {
    return Math.round((Number(value) || 0) / MONEY_DIVISOR * 10) / 10;
  }

  // Nhãn trục tung cho tiền: quy về đơn vị triệu đồng cho khỏi tràn chữ số.
  function moneyAxisLabel(value) {
    return vnNumber(value) + " tr";
  }

  function baseGrid() {
    return { left: 10, right: 16, top: 24, bottom: 38, containLabel: true };
  }

  function legend() {
    return { bottom: 0, icon: "circle", itemWidth: 10, itemHeight: 10, itemGap: 14, textStyle: { color: "#475569", fontSize: 12 } };
  }

  // Lát cắt tròn dùng chung cho mọi biểu đồ cơ cấu.
  //
  // Hai chế độ, chọn theo SỐ LÁT CẮT:
  //
  //   • Ít lát (<= 6): nhãn nằm quanh vành tròn, mỗi nhãn một dòng.
  //   • Nhiều lát (> 6): TẮT nhãn quanh vành, dồn toàn bộ tên + tỷ lệ xuống
  //     chú giải dọc bên phải. Phòng ban và chức vụ có tên tiếng Việt rất dài
  //     (vd "Bộ phận Công nghệ thông tin (IT - Information Technology)");
  //     nhãn hai dòng quanh vành tròn rộng ~380px chắc chắn chồng lên nhau và
  //     đè cả lên chú giải — ECharts có avoidLabelOverlap cũng không đủ chỗ.
  //     Đưa vào danh sách chú giải thì xếp dọc, không bao giờ đè.
  function pieOption(items, options) {
    var config = options || {};
    var rows = Array.isArray(items) ? items : [];
    var total = rows.reduce(function (sum, item) {
      return sum + (Number(item && item.GiaTri) || 0);
    }, 0);

    // Bảng tra tên -> tỷ lệ, để chú giải hiển thị kèm phần trăm như nhãn cũ.
    var percentByName = {};
    rows.forEach(function (item) {
      var value = Number(item && item.GiaTri) || 0;
      var percent = total > 0 ? Math.round((value / total) * 1000) / 10 : 0;
      percentByName[String(item.Nhan || "—")] = percent;
    });

    // Donut hai lát như "Theo giới tính" vẫn nên có nhãn: chỉ 2 chỗ, không đè.
    var dense = rows.length > 6;

    var baseLegend = {
      icon: "circle",
      itemWidth: 10,
      itemHeight: 10,
      textStyle: { color: "#475569" }
    };

    return {
      color: PIE_PALETTE,
      tooltip: {
        trigger: "item",
        confine: true,
        formatter: function (params) {
          // Tên đầy đủ luôn có ở đây, kể cả khi chú giải đã rút gọn chữ.
          return params.name + ": " + vnNumber(params.value) +
            (config.unit ? " " + config.unit : "") + " (" + params.percent + "%)";
        }
      },
      legend: dense
        ? Object.assign({}, baseLegend, {
            type: "scroll",
            orient: "vertical",
            right: 0,
            top: 12,
            bottom: 12,
            itemGap: 7,
            textStyle: {
              color: "#475569",
              fontSize: 11,
              width: 196,
              overflow: "truncate"
            },
            formatter: function (name) {
              return name + " · " + percentByName[name] + "%";
            }
          })
        : Object.assign({}, baseLegend, { bottom: 0 }),
      series: [
        {
          type: "pie",
          // Chừa chỗ hai bên cho nhãn khi có nhãn; khi dồn sang chú giải thì
          // đẩy vành tròn sang trái nhường nửa phải cho danh sách.
          radius: dense
            ? (config.donut ? ["42%", "64%"] : ["0%", "62%"])
            : (config.donut ? ["44%", "58%"] : ["0%", "56%"]),
          center: dense ? ["28%", "50%"] : ["50%", "45%"],
          avoidLabelOverlap: true,
          minAngle: 3,
          itemStyle: { borderColor: "#ffffff", borderWidth: 2, borderRadius: 6 },
          label: {
            show: !dense,
            formatter: function (params) {
              // Một dòng để hai nhãn cạnh nhau không đè lên nhau.
              return params.name + " " + Math.round(params.percent) + "%";
            },
            color: "#334155",
            fontSize: 11,
            lineHeight: 15
          },
          // Khi đã tắt nhãn thì đường dẫn nhãn cũng phải tắt, nếu không ECharts
          // vẫn vẽ các vạch gãy trỏ ra ngoài và trông như nhãn bị mất chữ.
          labelLine: { show: !dense, length: 10, length2: 6 },
          data: rows.map(function (item) {
            return { name: String(item.Nhan || "—"), value: Number(item.GiaTri) || 0 };
          })
        }
      ]
    };
  }

  // Cột ngang: hợp với tên phòng ban vì nhãn dài vẫn đọc được đủ chữ.
  function horizontalBarOption(items, options) {
    var config = options || {};
    var rows = (Array.isArray(items) ? items : []).slice();

    // Trục phạm trù của ECharts vẽ từ dưới lên; đảo lại để phần tử lớn nhất nằm trên.
    rows.reverse();

    return {
      grid: baseGrid(),
      tooltip: {
        trigger: "axis",
        axisPointer: { type: "shadow" },
        confine: true,
        valueFormatter: function (value) {
          return vnNumber(value) + (config.suffix || "");
        }
      },
      xAxis: {
        type: "value",
        axisLabel: { color: "#64748b", formatter: config.money ? moneyAxisLabel : "{value}" },
        splitLine: { lineStyle: { color: "#e2e8f0" } }
      },
      yAxis: {
        type: "category",
        data: rows.map(function (item) {
          return String(item.Nhan || "—");
        }),
        axisLabel: { color: "#334155", fontSize: 11, width: 130, overflow: "truncate" },
        axisTick: { show: false },
        axisLine: { lineStyle: { color: "#e2e8f0" } }
      },
      series: [
        {
          type: "bar",
          barMaxWidth: 22,
          itemStyle: { color: config.color || COLORS.royal, borderRadius: [0, 6, 6, 0] },
          data: rows.map(function (item) {
            return Number(config.value(item)) || 0;
          })
        }
      ]
    };
  }

  var BAR_PALETTE = [
    "#0ea5e9", "#f59e0b", "#10b981", "#8b5cf6",
    "#f43f5e", "#06b6d4", "#ec4899", "#6366f1"
  ];

  // Biểu đồ cột đứng bo tròn đỉnh (thống nhất cho toàn bộ 6 tab báo cáo).
  function verticalBarOption(items, options) {
    var config = options || {};
    var allRows = Array.isArray(items) ? items : [];
    var valueFn = config.value || function (item) { return Number(item && item.GiaTri) || 0; };
    var total = allRows.reduce(function (sum, item) {
      return sum + (Number(valueFn(item)) || 0);
    }, 0);

    var focusList = config.chartKey ? getFocusedList(config.chartKey) : [];
    var indexedRows = allRows.map(function (item, idx) {
      return { item: item, colorIdx: idx };
    });
    if (focusList.length > 0) {
      var focusMap = {};
      focusList.forEach(function (entry) { focusMap[entry.key] = true; });
      var matched = indexedRows.filter(function (entry) {
        return !!focusMap[String(entry.item && entry.item.Nhan || "—")];
      });
      if (matched.length > 0) indexedRows = matched;
    }

    var labelWidth = indexedRows.length > 6 ? 68 : (indexedRows.length > 4 ? 86 : 120);

    return {
      grid: { left: 10, right: 16, top: 28, bottom: indexedRows.length > 4 ? 44 : 26, containLabel: true },
      tooltip: {
        trigger: "axis",
        axisPointer: { type: "shadow" },
        confine: true,
        formatter: function (params) {
          var first = Array.isArray(params) ? params[0] : params;
          if (!first) return "";
          var val = Number(first.value) || 0;
          var pct = config.showPercent && total > 0
            ? " (" + (Math.round((val / total) * 1000) / 10) + "%)"
            : "";
          return "<strong>" + first.name + "</strong><br/>" +
            vnNumber(val) + (config.suffix || "") + pct;
        }
      },
      xAxis: {
        type: "category",
        data: indexedRows.map(function (entry) { return String(entry.item.Nhan || "—"); }),
        axisTick: { show: false },
        axisLine: { lineStyle: { color: "#e2e8f0" } },
        axisLabel: {
          color: "#475569",
          fontSize: 11,
          interval: 0,
          rotate: 0,
          width: labelWidth,
          lineHeight: 14,
          overflow: "truncate",
          ellipsis: "…"
        }
      },
      yAxis: {
        type: "value",
        name: config.yName || "",
        nameTextStyle: { color: "#94a3b8", fontSize: 11 },
        min: typeof config.min === "number" ? config.min : null,
        max: typeof config.max === "number" ? config.max : null,
        axisLabel: {
          color: "#64748b",
          formatter: config.money ? moneyAxisLabel : "{value}"
        },
        splitLine: { lineStyle: { color: "#f1f5f9", type: "dashed" } }
      },
      series: [
        {
          type: "bar",
          barMaxWidth: indexedRows.length === 1 ? 56 : 34,
          data: indexedRows.map(function (entry) {
            return {
              value: Number(valueFn(entry.item)) || 0,
              itemStyle: {
                color: config.singleColor || BAR_PALETTE[entry.colorIdx % BAR_PALETTE.length],
                borderRadius: [8, 8, 0, 0]
              }
            };
          })
        }
      ]
    };
  }

  // Bảng cấu hình cho từng khung biểu đồ trong _BaoCaoBoard.
  // Mọi hàm đọc từ `chartData` — payload JSON của board đang hiển thị.
  var CHART_BUILDERS = {
    "bien-dong-series": function () {
      var focusList = getFocusedList("bien-dong-series");
      if (focusList.length > 0) {
        return groupedCompareBarOption(
          focusList.map(function (f) { return f.label; }),
          [
            { name: "Quân số", color: "#0ea5e9", data: focusList.map(function (f) { return Number(f.dataset.focusQuanso) || 0; }) },
            { name: "Tuyển mới", color: "#10b981", data: focusList.map(function (f) { return Number(f.dataset.focusTuyenmoi) || 0; }) },
            { name: "Thôi việc", color: "#f43f5e", data: focusList.map(function (f) { return Number(f.dataset.focusNghiviec) || 0; }) }
          ],
          { yName: "Người" }
        );
      }
      var rows = (chartData.BienDong && chartData.BienDong.Series) || [];
      var quarterly = (chartData.SoSanhCacQuy || []).filter(function (item) { return item.Tab === "bien-dong"; });
      if (quarterly.length) rows = [0, 1, 2, 3].map(function (i) {
        return { Nhan: "Q" + (i + 1), CuoiKy: quarterly[0].Values[i], TuyenMoi: quarterly[1].Values[i], NghiViec: quarterly[2].Values[i] };
      });
      return {
        grid: baseGrid(),
        tooltip: { trigger: "axis", axisPointer: { type: "shadow" }, confine: true },
        legend: legend(),
        xAxis: {
          type: "category",
          data: rows.map(function (row) { return row.Nhan; }),
          axisTick: { show: false },
          axisLabel: { color: "#64748b", fontWeight: 600 },
          axisLine: { lineStyle: { color: "#e2e8f0" } }
        },
        yAxis: [
          {
            type: "value",
            name: "Người",
            nameTextStyle: { color: "#94a3b8" },
            axisLabel: { color: "#64748b" },
            splitLine: { lineStyle: { color: "#f1f5f9", type: "dashed" } }
          },
          {
            type: "value",
            name: "Quân số",
            nameTextStyle: { color: "#94a3b8" },
            axisLabel: { color: "#64748b" },
            splitLine: { show: false }
          }
        ],
        series: [
          {
            name: "Tuyển mới",
            type: "bar",
            barMaxWidth: 20,
            itemStyle: { color: "#10b981", borderRadius: [8, 8, 0, 0] },
            data: rows.map(function (row) { return row.TuyenMoi; })
          },
          {
            name: "Thôi việc",
            type: "bar",
            barMaxWidth: 20,
            itemStyle: { color: "#f43f5e", borderRadius: [8, 8, 0, 0] },
            data: rows.map(function (row) { return row.NghiViec; })
          },
          {
            name: quarterly.length ? "Quân số cuối quý" : "Quân số cuối tháng",
            type: "bar",
            yAxisIndex: 1,
            barMaxWidth: 20,
            itemStyle: { color: "#0ea5e9", borderRadius: [8, 8, 0, 0] },
            data: rows.map(function (row) { return row.CuoiKy; })
          }
        ]
      };
    },

    "bien-dong-phongban": function () {
      var rows = (chartData.BienDong && chartData.BienDong.TheoPhongBan) || [];
      return verticalBarOption(
        rows.map(function (row) {
          return { Nhan: row.PhongBan, GiaTri: row.QuanSo };
        }),
        { chartKey: "bien-dong-phongban", yName: "Người", suffix: " người", showPercent: true }
      );
    },

    "co-cau-phongban": function () {
      return verticalBarOption(chartData.CoCau && chartData.CoCau.TheoPhongBan, {
        chartKey: "co-cau-phongban", yName: "Người", suffix: " người", showPercent: true
      });
    },

    "co-cau-chucvu": function () {
      return verticalBarOption(chartData.CoCau && chartData.CoCau.TheoChucVu, {
        chartKey: "co-cau-chucvu", yName: "Người", suffix: " người", showPercent: true
      });
    },

    "co-cau-gioitinh": function () {
      return verticalBarOption(chartData.CoCau && chartData.CoCau.TheoGioiTinh, {
        chartKey: "co-cau-gioitinh", yName: "Người", suffix: " người", showPercent: true
      });
    },

    "hoc-van-trinhdo": function () {
      var rows = (chartData.HocVanThamNien && chartData.HocVanThamNien.TheoTrinhDo) || [];
      return verticalBarOption(rows, {
        chartKey: "hoc-van-trinhdo", yName: "Người", suffix: " người", showPercent: true
      });
    },

    "hoc-van-thamnien": function () {
      return verticalBarOption(chartData.HocVanThamNien && chartData.HocVanThamNien.TheoThamNien, {
        chartKey: "hoc-van-thamnien", yName: "Người", suffix: " người", showPercent: true
      });
    },

    "hoc-van-mucluong": function () {
      var rows = (chartData.HocVanThamNien && chartData.HocVanThamNien.TheoMucLuong) || [];
      return verticalBarOption(rows, {
        chartKey: "hoc-van-mucluong", yName: "Người", suffix: " người", showPercent: true
      });
    },

    "quy-luong-series": function () {
      var focusList = getFocusedList("quy-luong-series");
      if (focusList.length > 0) {
        return groupedCompareBarOption(
          focusList.map(function (f) { return f.label; }),
          [
            { name: "Tổng lương (Gross)", color: "#0ea5e9", data: focusList.map(function (f) { return millions(f.dataset.focusGross); }) },
            { name: "Khấu trừ", color: "#f43f5e", data: focusList.map(function (f) { return millions(f.dataset.focusKhautru); }) },
            { name: "Thực nhận (Net)", color: "#10b981", data: focusList.map(function (f) { return millions(f.dataset.focusThucnhan); }) }
          ],
          {
            yName: "Triệu đồng",
            money: true,
            valueFormatter: function (value) { return vnNumber(value) + " triệu đồng"; }
          }
        );
      }
      var rows = (chartData.QuyLuong && chartData.QuyLuong.Series) || [];
      return {
        grid: baseGrid(),
        tooltip: {
          trigger: "axis",
          axisPointer: { type: "shadow" },
          confine: true,
          valueFormatter: function (value) {
            return vnNumber(value) + " triệu đồng";
          }
        },
        legend: legend(),
        xAxis: {
          type: "category",
          data: rows.map(function (row) { return row.Nhan; }),
          axisTick: { show: false },
          axisLabel: { color: "#64748b", fontWeight: 600 },
          axisLine: { lineStyle: { color: "#e2e8f0" } }
        },
        yAxis: {
          type: "value",
          name: "Triệu đồng",
          nameTextStyle: { color: "#94a3b8" },
          axisLabel: { color: "#64748b", formatter: moneyAxisLabel },
          splitLine: { lineStyle: { color: "#f1f5f9", type: "dashed" } }
        },
        series: [
          {
            name: "Tổng lương (Gross)",
            type: "bar",
            barMaxWidth: 22,
            itemStyle: { color: "#0ea5e9", borderRadius: [8, 8, 0, 0] },
            data: rows.map(function (row) { return millions(row.ThucChi); })
          },
          {
            name: "Thực nhận (Net)",
            type: "bar",
            barMaxWidth: 22,
            itemStyle: { color: "#10b981", borderRadius: [8, 8, 0, 0] },
            data: rows.map(function (row) { return millions(row.ThucNhan); })
          }
        ]
      };
    },

    "quy-luong-phongban": function () {
      var rows = (chartData.QuyLuong && chartData.QuyLuong.TheoPhongBan) || [];
      return verticalBarOption(
        rows.map(function (row) {
          return { Nhan: row.PhongBan, GiaTri: millions(row.ThucChi) };
        }),
        { chartKey: "quy-luong-phongban", yName: "Triệu đồng", money: true, suffix: " triệu đồng" }
      );
    },

    "quy-luong-cocau": function () {
      var coCau = chartData.QuyLuong && chartData.QuyLuong.CoCauThanhPhan;
      var rows = (coCau && coCau.DanhSach) || [];
      return verticalBarOption(
        rows.map(function (item) {
          return { Nhan: item.TenThanhPhan, GiaTri: millions(item.SoTien) };
        }),
        { chartKey: "quy-luong-cocau", yName: "Triệu đồng", money: true, suffix: " triệu đồng", showPercent: true }
      );
    },

    "quy-luong-biendong": function () {
      var pt = chartData.QuyLuong && chartData.QuyLuong.PhanTichChenhLech;
      var rows = (pt && pt.YeuToBienDong) || [];
      return {
        grid: { left: 12, right: 16, top: 28, bottom: 42, containLabel: true },
        tooltip: {
          trigger: "axis",
          axisPointer: { type: "shadow" },
          confine: true,
          valueFormatter: function (value) {
            var n = Number(value) || 0;
            return (n > 0 ? "+" : "") + vnNumber(n) + " triệu đồng";
          }
        },
        xAxis: {
          type: "category",
          data: rows.map(function (r) { return r.TenYeuTo; }),
          axisTick: { show: false },
          axisLine: { lineStyle: { color: "#e2e8f0" } },
          axisLabel: { color: "#475569", fontSize: 11, interval: 0, width: 96, overflow: "truncate" }
        },
        yAxis: {
          type: "value",
          name: "Triệu đồng",
          nameTextStyle: { color: "#94a3b8" },
          axisLabel: { color: "#64748b", formatter: moneyAxisLabel },
          splitLine: { lineStyle: { color: "#f1f5f9", type: "dashed" } }
        },
        series: [
          {
            type: "bar",
            barMaxWidth: 32,
            data: rows.map(function (r) {
              var val = millions(r.ChenhLech);
              return {
                value: val,
                itemStyle: {
                  color: val > 0 ? "#f43f5e" : (val < 0 ? "#10b981" : COLORS.muted),
                  borderRadius: val >= 0 ? [8, 8, 0, 0] : [0, 0, 8, 8]
                }
              };
            })
          }
        ]
      };
    },

    "chuyen-can-series": function () {
      var focusList = getFocusedList("chuyen-can-series");
      if (focusList.length > 0) {
        return groupedCompareBarOption(
          focusList.map(function (f) { return f.label; }),
          [
            { name: "Số lần vi phạm", color: "#f43f5e", data: focusList.map(function (f) { return Number(f.dataset.focusSolan) || 0; }) },
            { name: "Phút đi trễ", color: "#f59e0b", data: focusList.map(function (f) { return Number(f.dataset.focusTre) || 0; }) },
            { name: "Phút về sớm", color: "#8b5cf6", data: focusList.map(function (f) { return Number(f.dataset.focusSom) || 0; }) }
          ],
          { yName: "Giá trị" }
        );
      }
      var rows = (chartData.ChuyenCan && chartData.ChuyenCan.Series) || [];
      var quarterly = (chartData.SoSanhCacQuy || []).filter(function (item) { return item.Tab === "chuyen-can"; });
      if (quarterly.length) rows = [0, 1, 2, 3].map(function (i) {
        return { Nhan: "Q" + (i + 1), TyLeChuyenCan: quarterly[0].Values[i], ViPham: quarterly[1].Values[i] };
      });
      return {
        grid: baseGrid(),
        tooltip: { trigger: "axis", axisPointer: { type: "shadow" }, confine: true },
        legend: legend(),
        xAxis: {
          type: "category",
          data: rows.map(function (row) { return row.Nhan; }),
          axisTick: { show: false },
          axisLabel: { color: "#64748b", fontWeight: 600 },
          axisLine: { lineStyle: { color: "#e2e8f0" } }
        },
        yAxis: [
          {
            type: "value",
            name: "%",
            min: 0,
            max: 100,
            nameTextStyle: { color: "#94a3b8" },
            axisLabel: { color: "#64748b" },
            splitLine: { lineStyle: { color: "#f1f5f9", type: "dashed" } }
          },
          {
            type: "value",
            name: "Lượt",
            nameTextStyle: { color: "#94a3b8" },
            axisLabel: { color: "#64748b" },
            splitLine: { show: false }
          }
        ],
        series: [
          {
            name: "Tỷ lệ chuyên cần (%)",
            type: "bar",
            barMaxWidth: 22,
            itemStyle: { color: "#10b981", borderRadius: [8, 8, 0, 0] },
            data: rows.map(function (row) { return row.TyLeChuyenCan; })
          },
          {
            name: "Lượt vi phạm",
            type: "bar",
            yAxisIndex: 1,
            barMaxWidth: 22,
            itemStyle: { color: "#f43f5e", borderRadius: [8, 8, 0, 0] },
            data: rows.map(function (row) { return row.ViPham; })
          }
        ]
      };
    },

    "chuyen-can-phongban": function () {
      var rows = (chartData.ChuyenCan && chartData.ChuyenCan.TheoPhongBan) || [];
      return verticalBarOption(
        rows.map(function (row) {
          return { Nhan: row.Nhan, GiaTri: row.TyLe };
        }),
        { chartKey: "chuyen-can-phongban", yName: "%", min: 0, max: 100, suffix: "% chuyên cần" }
      );
    },

    "su-kien-loai": function () {
      var focusList = getFocusedList("su-kien-loai");
      if (focusList.length > 0) {
        return groupedCompareBarOption(
          focusList.map(function (f) { return f.label; }),
          [
            { name: "Ngân sách", color: "#0ea5e9", data: focusList.map(function (f) { return millions(f.dataset.focusNgansach); }) },
            { name: "Đã phân bổ", color: "#10b981", data: focusList.map(function (f) { return millions(f.dataset.focusPhanbo); }) }
          ],
          {
            yName: "Triệu đồng",
            money: true,
            valueFormatter: function (value) { return vnNumber(value) + " triệu đồng"; }
          }
        );
      }
      return verticalBarOption(chartData.SuKien && chartData.SuKien.TheoLoai, {
        chartKey: "su-kien-loai", yName: "Sự kiện", suffix: " sự kiện", showPercent: true
      });
    },

    "su-kien-danhgia": function () {
      return verticalBarOption(chartData.SuKien && chartData.SuKien.TheoDanhGia, {
        chartKey: "su-kien-danhgia", yName: "Lượt", suffix: " lượt", showPercent: true
      });
    }
  };

  // Đọc payload JSON của board đang hiển thị.
  // Controller serialize bằng bộ mã hoá MẶC ĐỊNH của System.Text.Json nên ký tự "<"
  // đã bị thoát sang dạng thực thể Unicode (mã điểm mã 003C) — nội dung trong thẻ
  // script luôn là JSON hợp lệ và không thể đóng thẻ để chèn mã.
  function readChartData() {
    var node = boardHost.querySelector("[data-baocao-chart-data]");
    if (!node) {
      console.warn("[BaoCao] Không tìm thấy khối dữ liệu biểu đồ.");
      return {};
    }
    try {
      return JSON.parse(node.textContent || "{}");
    } catch (error) {
      console.warn("[BaoCao] Dữ liệu biểu đồ không phải JSON hợp lệ:", error);
      return {};
    }
  }

  function currentBoard() {
    return boardHost.querySelector("[data-baocao-board]");
  }

  function visiblePanel() {
    return boardHost.querySelector('[data-baocao-panel="' + activeTab + '"]');
  }

  function disposeCharts() {
    chartInstances.forEach(function (instance) {
      try {
        instance.dispose();
      } catch (error) {
        console.warn("[BaoCao] Không huỷ được biểu đồ:", error);
      }
    });
    chartInstances.clear();
  }

  // Dựng biểu đồ cho các khung đang thực sự nhìn thấy.
  //
  // Chỉ dựng khi khung đã lộ ra: ECharts đọc kích thước phần tử ngay lúc khởi tạo,
  // nên dựng sẵn một khung còn `hidden` sẽ cho ra canvas 0×0 và cảnh báo của thư viện.
  // Khởi tạo muộn + giữ lại instance (không huỷ khi đổi tab) vừa đúng kích thước
  // vừa khỏi dựng lại mỗi lần người dùng quay về tab cũ.
  function renderCharts() {
    if (!window.echarts) {
      // CDN bị chặn hoặc mất mạng: báo rõ thay vì để khung trống không lời giải thích.
      Array.prototype.forEach.call(boardHost.querySelectorAll(".baocao-chart"), function (el) {
        el.classList.add("is-unavailable");
        el.textContent = "Không tải được thư viện biểu đồ (ECharts). Số liệu vẫn xem được ở bảng bên dưới.";
      });
      return;
    }

    var panel = visiblePanel();
    if (!panel) return;

    var quarterSection = boardHost.querySelector('[data-quarter-comparison="' + activeTab + '"]');
    var chartElements = Array.from(panel.querySelectorAll(".baocao-chart"));
    if (quarterSection) chartElements.push.apply(chartElements, quarterSection.querySelectorAll(".baocao-chart"));
    chartElements.forEach(function (el) {
      var key = el.getAttribute("data-chart");
      var builder = CHART_BUILDERS[key];
      if (key === "quarter-" + activeTab) builder = function () {
        var metrics = (chartData.SoSanhCacQuy || []).filter(function (item) { return item.Tab === activeTab; });
        var select = quarterSection.querySelector("[data-quarter-metric]");
        var idx = select ? Number(select.value) : 0;
        var metric = metrics[idx] || metrics[0];
        if (!metric) return {};
        var qColors = ["#0ea5e9", "#f59e0b", "#10b981", "#8b5cf6"];
        var activeLabel = quarterSection.querySelector('[data-quarter-active-label="' + activeTab + '"]');
        if (activeLabel) activeLabel.textContent = metric.Label + " (" + metric.Unit + ")";
        quarterSection.querySelectorAll("[data-quarter-row]").forEach(function (row) {
          row.classList.toggle("is-selected", Number(row.getAttribute("data-quarter-row")) === idx);
        });
        return {
          grid: { left: 12, right: 16, top: 28, bottom: 24, containLabel: true },
          tooltip: {
            trigger: "axis",
            axisPointer: { type: "shadow" },
            confine: true
          },
          xAxis: {
            type: "category",
            data: ["Q1", "Q2", "Q3", "Q4"],
            axisTick: { show: false },
            axisLine: { lineStyle: { color: "#e2e8f0" } },
            axisLabel: { color: "#64748b", fontWeight: 600 }
          },
          yAxis: {
            type: "value",
            name: metric.Unit,
            nameTextStyle: { color: "#94a3b8", fontSize: 11 },
            axisLabel: { color: "#64748b" },
            splitLine: { lineStyle: { color: "#f1f5f9", type: "dashed" } }
          },
          series: [{
            name: metric.Label,
            type: "bar",
            barMaxWidth: 36,
            data: (metric.Values || []).map(function (v, i) {
              return {
                value: v,
                itemStyle: {
                  color: qColors[i % qColors.length],
                  borderRadius: [8, 8, 0, 0]
                }
              };
            })
          }]
        };
      };
      if (!key || !builder) return;

      var instance = chartInstances.get(key);
      if (!instance || instance.isDisposed()) {
        instance = window.echarts.init(el, null, { renderer: "canvas" });
        chartInstances.set(key, instance);
        instance.on("click", function (params) {
          if (!params || !params.name) return;
          if (key === "bien-dong-series" || key === "quy-luong-series" || key === "chuyen-can-series" || key === "quy-luong-biendong" || key.indexOf("quarter-") === 0) return;
          toggleChartFocus(key, String(params.name), String(params.name));
        });
      }
      instance.setOption(builder(), true);
      instance.resize();
    });
  }

  boardHost.addEventListener("change", function (event) {
    if (event.target.matches("[data-quarter-metric]")) renderCharts();
  });

  boardHost.addEventListener("click", function (event) {
    var resetBtn = event.target.closest("[data-focus-reset]");
    if (resetBtn) {
      clearChartFocus(resetBtn.getAttribute("data-focus-reset"));
      return;
    }

    var focusRow = event.target.closest("[data-focus-chart]");
    if (focusRow) {
      var chartKey = focusRow.getAttribute("data-focus-chart");
      var focusKey = focusRow.getAttribute("data-focus-key");
      var focusLabel = focusRow.getAttribute("data-focus-label") || focusKey;
      toggleChartFocus(chartKey, focusKey, focusLabel, Object.assign({}, focusRow.dataset));
      return;
    }

    var row = event.target.closest("[data-quarter-row]");
    if (!row) return;
    var section = row.closest("[data-quarter-comparison]");
    if (!section) return;
    var select = section.querySelector("[data-quarter-metric]");
    if (!select) return;
    var nextIndex = row.getAttribute("data-quarter-row");
    if (select.value !== nextIndex) {
      select.value = nextIndex;
      renderCharts();
    }
  });

  // ═══════════════════════════════════════════════════════════════════════
  //  CHUYỂN TAB (phía client, KHÔNG gọi mạng)
  // ═══════════════════════════════════════════════════════════════════════

  function applyTab(tab, options) {
    var config = options || {};
    var panels = boardHost.querySelectorAll("[data-baocao-panel]");
    var hasPanel = false;

    Array.prototype.forEach.call(panels, function (panel) {
      var isTarget = panel.getAttribute("data-baocao-panel") === tab;
      if (isTarget) hasPanel = true;
      panel.hidden = !isTarget;
    });

    // Tab được yêu cầu không tồn tại — ví dụ tài khoản không có quyền xem quỹ lương
    // nên khối 10.4 không được render: lùi về tab đầu tiên đang có mặt.
    if (!hasPanel) {
      var fallback = availableTabs()[0];
      if (fallback && fallback !== tab) {
        applyTab(fallback, { persist: config.persist, pushUrl: config.pushUrl });
      }
      return;
    }

    activeTab = tab;
    boardHost.querySelectorAll("[data-quarter-comparison]").forEach(function (section) {
      section.hidden = section.dataset.quarterComparison !== tab;
    });
    boardHost.querySelectorAll("[data-comparison-payroll]").forEach(function (row) {
      if (tab === "quy-luong") row.hidden = row.dataset.comparisonPayroll !== "true";
      else if (tab === "chuyen-can" || tab === "su-kien" || tab === "hoc-van") row.hidden = row.dataset.comparisonTab !== tab;
      else row.hidden = row.dataset.comparisonPayrollOnly === "true" || row.dataset.comparisonSpecificOnly === "true";
    });
    boardHost.querySelectorAll("[data-comparison-payroll-note]").forEach(function (note) { note.hidden = tab !== "quy-luong"; });
    boardHost.querySelectorAll("[data-comparison-personnel-note]").forEach(function (note) { note.hidden = tab !== "hoc-van"; });
    var appliedBoard = currentBoard();
    if (appliedBoard) appliedBoard.dataset.tab = tab;

    if (tabsNav) {
      Array.prototype.forEach.call(tabsNav.querySelectorAll("[data-baocao-tab]"), function (button) {
        var isActive = button.getAttribute("data-baocao-tab") === tab;
        button.classList.toggle("is-active", isActive);
        button.setAttribute("aria-pressed", isActive ? "true" : "false");
      });
    }

    if (tabInput) tabInput.value = tab;
    if (config.persist !== false) writeStoredTab(tab);

    var panel = visiblePanel();
    if (panel) {
      panel.classList.remove("in-place-enter");
      void panel.offsetWidth;
      panel.classList.add("in-place-enter");
    }

    renderCharts();

    if (config.pushUrl) {
      window.history.pushState({ baocaoTab: tab }, "", buildCurrentExportUrl(root.getAttribute("data-baocao-endpoint") || window.location.pathname));
    }
  }

  // Ghép tham số bộ lọc hiện tại vào URL. Ô đang bị `disabled` (tháng khi xem theo
  // quý, hoặc ngược lại) tự động bị FormData bỏ qua — đúng như mong muốn.
  function buildUrl(base) {
    var result = base instanceof URL ? base : new URL(String(base), window.location.origin);
    if (filterForm) {
      new FormData(filterForm).forEach(function (value, key) {
        var normalized = String(value).trim();
        if (normalized) {
          result.searchParams.set(key, normalized);
        } else {
          result.searchParams.delete(key);
        }
      });
    }
    if (activeTab) result.searchParams.set("tab", activeTab);
    return result;
  }

  // ═══════════════════════════════════════════════════════════════════════
  //  NẠP LẠI VÙNG DỮ LIỆU TẠI CHỖ (AJAX)
  // ═══════════════════════════════════════════════════════════════════════

  function setLoading(isLoading) {
    if (loadingBar) loadingBar.hidden = !isLoading;
    boardHost.setAttribute("aria-busy", isLoading ? "true" : "false");
    boardHost.classList.toggle("is-loading", isLoading);
  }

  function showError(message) {
    var toast = document.createElement("div");
    toast.className = "baocao-toast";
    toast.setAttribute("role", "alert");
    toast.textContent = message || "Không thể cập nhật báo cáo.";
    boardHost.appendChild(toast);
    window.setTimeout(function () {
      toast.classList.add("is-leaving");
      window.setTimeout(function () { toast.remove(); }, 240);
    }, 4600);
  }

  function replaceBoard(nextBoard) {
    var oldBoard = currentBoard();
    var adopted = document.adoptNode(nextBoard);

    // Huỷ biểu đồ cũ TRƯỚC khi gỡ DOM: ECharts vẫn giữ con trỏ tới canvas đã bị bỏ,
    // không huỷ sẽ rò rỉ và làm canvas mới không vẽ được.
    disposeCharts();
    focusedItems = {};

    if (oldBoard) {
      oldBoard.replaceWith(adopted);
    } else {
      boardHost.appendChild(adopted);
    }

    chartData = readChartData();

    adopted.classList.remove("in-place-enter");
    void adopted.offsetWidth;
    adopted.classList.add("in-place-enter");

    // Đếm số + lướt vào + hào quang vàng kim cho đúng vùng vừa thay (rule 5.1 - 5.4).
    // Phần tử mới chưa có data-count-done nên HotelMotion đếm lại từ 0.
    window.HotelMotion?.applyEntrance?.(adopted);
  }

  // Server-rendered state is authoritative, including omitted/reset parameters.
  function syncFormFromUrl(targetUrl, preserveTab) {
    if (!filterForm) return;
    var board = currentBoard();
    var data = board ? board.dataset : {};
    ["ky", "nam", "thang", "quy", "phongBan"].forEach(function (key) {
      var field = filterForm.querySelector('select[name="' + key + '"]');
      if (!field) return;
      var nextValue = data[key] !== undefined ? data[key] : (targetUrl.searchParams.get(key) || "");
      if (key === "quy" && nextValue === "") return;
      field.value = nextValue;
    });
    syncPeriodFields();
    var tab = normalizeTab(preserveTab ? activeTab : (data.tab || targetUrl.searchParams.get("tab")));
    if (tab) applyTab(tab, { persist: true, pushUrl: false });
  }

  async function refresh(targetUrl, pushHistory) {
    if (typeof pushHistory === "undefined") pushHistory = true;
    var next = targetUrl instanceof URL ? targetUrl : new URL(String(targetUrl), window.location.origin);

    if (activeAbort) activeAbort.abort();
    activeAbort = new AbortController();
    var signal = activeAbort.signal;

    setLoading(true);
    try {
      var response = await fetch(next.toString(), {
        headers: { "X-Requested-With": "XMLHttpRequest", Accept: "text/html" },
        signal: signal
      });

      if (!response.ok) {
        throw new Error("Máy chủ trả về mã " + response.status + ".");
      }

      var html = await response.text();
      if (signal.aborted) return;
      var parsed = new DOMParser().parseFromString(html, "text/html");
      var nextBoard = parsed.querySelector("[data-baocao-board]");
      if (!nextBoard) {
        throw new Error("Dữ liệu trả về không đúng cấu trúc.");
      }

      replaceBoard(nextBoard);
      syncFormFromUrl(next, pushHistory);
      if (pushHistory) {
        window.history.pushState({}, "", buildCurrentExportUrl(root.getAttribute("data-baocao-endpoint") || window.location.pathname));
      }
    } catch (error) {
      if (error && error.name === "AbortError") return;
      syncFormFromUrl(new URL(window.location.href), true);
      window.history.replaceState({}, "", buildCurrentExportUrl(root.getAttribute("data-baocao-endpoint") || window.location.pathname));
      console.warn("[BaoCao] Lỗi nạp lại vùng dữ liệu:", error);
      showError(error instanceof Error ? error.message : null);
    } finally {
      if (activeAbort && activeAbort.signal === signal) {
        setLoading(false);
      }
    }
  }

  // ═══════════════════════════════════════════════════════════════════════
  //  GẮN SỰ KIỆN
  // ═══════════════════════════════════════════════════════════════════════

  // Ô tháng và ô quý chỉ hiện đúng một ô theo kiểu kỳ đang chọn.
  function syncPeriodFields() {
    if (!kySelect) return;
    var kind = String(kySelect.value || "THANG").toUpperCase();

    root.querySelectorAll("[data-baocao-ky-pill]").forEach(function (btn) {
      var isActive = btn.getAttribute("data-baocao-ky-pill") === kind;
      btn.classList.toggle("is-active", isActive);
      btn.setAttribute("aria-pressed", isActive ? "true" : "false");
    });

    if (monthField) {
      var showMonth = kind === "THANG";
      monthField.hidden = !showMonth;
      var monthSelect = monthField.querySelector("select");
      if (monthSelect) monthSelect.disabled = !showMonth;
    }
    if (quarterField) {
      var showQuarter = kind === "QUY";
      quarterField.hidden = !showQuarter;
      var quarterSelect = quarterField.querySelector("select");
      if (quarterSelect) quarterSelect.disabled = !showQuarter;
    }
  }

  var kyGroup = root.querySelector("[data-baocao-ky-group]");
  if (kyGroup && kySelect && filterForm) {
    kyGroup.addEventListener("click", function (event) {
      var pill = event.target.closest("[data-baocao-ky-pill]");
      if (!pill) return;
      var nextVal = pill.getAttribute("data-baocao-ky-pill");
      if (!nextVal || kySelect.value === nextVal) return;
      kySelect.value = nextVal;
      syncPeriodFields();
      refresh(buildUrl(url("action", filterForm)));
    });
  }

  if (tabsNav) {
    tabsNav.addEventListener("click", function (event) {
      var button = event.target.closest("[data-baocao-tab]");
      if (!button || !tabsNav.contains(button)) return;
      event.preventDefault();
      applyTab(normalizeTab(button.getAttribute("data-baocao-tab")), { persist: true, pushUrl: true });
    });
  }

  if (filterForm) {
    // Chặn submit mặc định: mọi thay đổi bộ lọc đều đi qua AJAX, không nạp lại trang.
    filterForm.addEventListener("submit", function (event) {
      event.preventDefault();
      refresh(buildUrl(url("action", filterForm)));
    });

    filterForm.addEventListener("change", function (event) {
      if (event.target === kySelect) {
        syncPeriodFields();
      }
      // Đổi bất kỳ ô lọc nào cũng cập nhật ngay, không cần bấm "Áp dụng".
      refresh(buildUrl(url("action", filterForm)));
    });
  }

  var resetLink = root.querySelector("[data-baocao-reset]");
  if (resetLink) {
    resetLink.addEventListener("click", function (event) {
      event.preventDefault();
      refresh(new URL(
        resetLink.getAttribute("href") || root.getAttribute("data-baocao-endpoint"),
        window.location.origin
      ), true);
    });
  }

  // Export and history use server-applied board filters, never pending form edits.
  function buildCurrentExportUrl(baseEndpoint) {
    var result = new URL(baseEndpoint, window.location.origin);
    var board = currentBoard();
    var data = board ? board.dataset : {};
    ["ky", "nam", "thang", "quy", "phongBan"].forEach(function (key) {
      if (data[key]) result.searchParams.set(key, data[key]);
    });
    if (activeTab) {
      result.searchParams.set("tab", activeTab);
    }
    return result.toString();
  }

  var exportButton = root.querySelector("[data-baocao-export]");
  if (exportButton) {
    exportButton.addEventListener("click", function () {
      var endpoint = root.getAttribute("data-baocao-export-endpoint") || "/BaoCao/Export";
      window.location.href = buildCurrentExportUrl(endpoint);
    });
  }

  var exportExcelButton = root.querySelector("[data-baocao-export-excel]");
  if (exportExcelButton) {
    exportExcelButton.addEventListener("click", function () {
      var endpoint = root.getAttribute("data-baocao-export-excel-endpoint") || "/BaoCao/ExportExcel";
      window.location.href = buildCurrentExportUrl(endpoint);
    });
  }

  var printButton = root.querySelector("[data-baocao-print]");
  if (printButton) {
    printButton.addEventListener("click", function () {
      var endpoint = root.getAttribute("data-baocao-print-endpoint") || "/BaoCao/Print";
      window.open(buildCurrentExportUrl(endpoint), "_blank");
    });
  }

  // ═══════════════════════════════════════════════════════════════════════
  //  DRILL-DOWN MODAL CHI TIẾT ĐỐI CHỨNG (Task 9)
  // ═══════════════════════════════════════════════════════════════════════
  async function openDrillDown(drillType) {
    var modalEl = document.getElementById("baocaoDetailsModal");
    var contentEl = document.getElementById("baocaoDetailsContent");
    if (!modalEl || !contentEl) return;

    // Teleport modal ra trực tiếp document.body để không bị giữ trong stacking context
    // của .in-place-container (will-change: transform) nằm dưới .modal-backdrop.
    if (modalEl.parentElement !== document.body) {
      document.body.appendChild(modalEl);
    }

    contentEl.innerHTML = '<div class="p-5 text-center text-muted"><div class="spinner-border text-primary mb-3" role="status"></div><div class="fw-semibold">Đang nạp dữ liệu chi tiết...</div></div>';

    var modalInstance = null;
    if (window.bootstrap && window.bootstrap.Modal) {
      modalInstance = window.bootstrap.Modal.getOrCreateInstance(modalEl);
      modalInstance.show();
    } else {
      modalEl.classList.add("show");
      modalEl.style.display = "block";
    }

    try {
      var detailsEndpoint = root.getAttribute("data-baocao-details-endpoint") || "/BaoCao/Details";
      var fetchUrl = new URL(detailsEndpoint, window.location.origin);
      fetchUrl = new URL(buildCurrentExportUrl(detailsEndpoint));
      fetchUrl.searchParams.set("type", drillType);

      var resp = await fetch(fetchUrl.toString(), {
        headers: { "X-Requested-With": "XMLHttpRequest", Accept: "text/html" }
      });
      if (!resp.ok) {
        throw new Error("Máy chủ trả về mã " + resp.status);
      }
      var html = await resp.text();
      contentEl.innerHTML = html;

      var detailSearch = contentEl.querySelector("[data-baocao-details-search]");
      if (detailSearch) {
        detailSearch.addEventListener("input", function () {
          var query = detailSearch.value.trim().toLocaleLowerCase("vi");
          var visible = 0;
          contentEl.querySelectorAll("tbody tr").forEach(function (row) {
            row.hidden = !row.textContent.toLocaleLowerCase("vi").includes(query);
            if (!row.hidden) visible++;
          });
          var count = contentEl.querySelector("[data-baocao-detail-visible]");
          var empty = contentEl.querySelector("[data-baocao-detail-no-match]");
          if (count) count.textContent = visible;
          if (empty) empty.hidden = visible !== 0;
        });
      }
      var detailSwitch = contentEl.querySelector("[data-baocao-details-switch]");
      if (detailSwitch) detailSwitch.addEventListener("click", function () {
        openDrillDown(detailSwitch.getAttribute("data-baocao-details-switch"));
      });

    } catch (err) {
      contentEl.innerHTML = '<div class="modal-header border-0 pb-0"><h5 class="modal-title fw-bold text-danger"><i class="bi bi-exclamation-triangle-fill me-2"></i>Không thể tải chi tiết</h5><button type="button" class="btn-close" data-bs-dismiss="modal"></button></div><div class="modal-body text-danger py-4">' + (err.message || "Đã xảy ra lỗi khi tải dữ liệu.") + '</div><div class="modal-footer border-0"><button type="button" class="btn btn-sm btn-outline-secondary" data-bs-dismiss="modal">Đóng</button></div>';
    }
  }

  // Bắt sự kiện click drill-down trên toàn bộ bảng báo cáo
  root.addEventListener("click", function (event) {
    var trigger = event.target.closest("[data-baocao-drill]");
    if (!trigger) return;
    event.preventDefault();
    var drillType = trigger.getAttribute("data-baocao-drill");
    if (drillType) {
      openDrillDown(drillType);
    }
  });

  // Nút quay lại / tiến của trình duyệt: nạp lại đúng vùng dữ liệu theo URL mới (không push duplicate).
  window.addEventListener("popstate", function () {
    refresh(new URL(window.location.href), false);
  });

  // Đổi kích thước cửa sổ: chỉ co giãn biểu đồ đang hiển thị.
  var resizeTimer = null;
  window.addEventListener("resize", function () {
    if (resizeTimer) window.clearTimeout(resizeTimer);
    resizeTimer = window.setTimeout(function () {
      var panel = visiblePanel();
      if (!panel) return;
      Array.prototype.forEach.call(panel.querySelectorAll(".baocao-chart"), function (el) {
        var instance = chartInstances.get(el.getAttribute("data-chart"));
        if (instance && !instance.isDisposed()) instance.resize();
      });
    }, 180);
  });

  // ═══════════════════════════════════════════════════════════════════════
  //  KHỞI ĐỘNG
  // ═══════════════════════════════════════════════════════════════════════
  function boot() {
    syncPeriodFields();
    chartData = readChartData();

    // Tab trên URL (?tab=) thắng localStorage để deep-link luôn mở đúng báo cáo;
    // URL không nêu tab thì mới nhớ lại lần xem trước.
    var available = availableTabs();
    var requested = normalizeTab(root.getAttribute("data-baocao-tab"));
    if (available.indexOf(requested) < 0) requested = normalizeTab(readStoredTab());
    if (available.indexOf(requested) < 0) requested = available[0] || "bien-dong";

    applyTab(requested, { persist: true, pushUrl: false });
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", boot);
  } else {
    boot();
  }
})();
