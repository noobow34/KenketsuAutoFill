// 本番（ラブラッド）の問診画面を、保存した HTML の上で真似るためのスクリプト。
// 本番の外部スクリプト（jQuery / Salesforce）は読み込まないので、必要な部分だけをここで代用する。
//
// 再現すること
//  - 「次へ」: 表示中の質問がすべて回答済みになるまで is-disabled（本番の外部 JS の動きを近似）
//  - 「次へ」: window.MOCK_NEXT のページへ移動
//  - 「確認」（最終送信）: submitted.html へ移動 → テスト側で「押してしまった」と判定する
//  - 「はい」で詳細欄が出る / 「服薬」で薬の種類が出る: ページ内の displayOption / changeDisplay（本番のまま）
(function () {
  'use strict';

  // --- jQuery の最小限の代用（ページ内スクリプトが $ を使うため） ---
  function MiniQuery(selector) {
    var list = [];
    try {
      if (typeof selector === 'string') {
        list = Array.prototype.slice.call(document.querySelectorAll(selector.replace(/:eq\(\d+\)/g, '')));
        var eq = /:eq\((\d+)\)/.exec(selector);
        if (eq) list = list[+eq[1]] ? [list[+eq[1]]] : [];
      } else if (selector && selector.nodeType) {
        list = [selector];
      }
    } catch (e) { list = []; }
    var api = {
      length: list.length,
      prop: function (k, v) { if (v === undefined) return list[0] ? list[0][k] : undefined; list.forEach(function (e) { e[k] = v; }); return api; },
      val: function (v) { if (v === undefined) return list[0] ? list[0].value : undefined; list.forEach(function (e) { e.value = v; }); return api; },
      show: function () { list.forEach(function (e) { e.style.display = ''; }); return api; },
      hide: function () { list.forEach(function (e) { e.style.display = 'none'; }); return api; },
      on: function () { return api; }, click: function () { return api; }, each: function () { return api; },
      addClass: function (c) { list.forEach(function (e) { e.classList.add(c); }); return api; },
      removeClass: function (c) { list.forEach(function (e) { e.classList.remove(c); }); return api; },
    };
    return api;
  }
  if (typeof window.$ !== 'function') {
    window.$ = window.jQuery = function (arg) {
      if (typeof arg === 'function') { try { arg(); } catch (e) { /* 本番専用の初期化は無視 */ } return; }
      return MiniQuery(arg);
    };
  }
  // ページ内スクリプトが参照する本番専用オブジェクトのダミー
  ['medErrorMessageInline', 'errorMessageDialogBtn', 'errorMessageDialog'].forEach(function (n) {
    if (!window[n]) window[n] = { show: function () {}, hide: function () {} };
  });
  if (typeof window.disableEnterPressOnInput !== 'function') window.disableEnterPressOnInput = function () {};
  window.translateValPost = function () {};

  // --- 表示判定 ---
  function visible(el) {
    for (var e = el; e && e !== document.body; e = e.parentElement) {
      if (e.style && e.style.display === 'none') return false;
      if (e.hidden) return false;
    }
    return true;
  }
  function labelOf(el) {
    var t = (el.innerText || el.value || '').replace(/\s+/g, ' ').trim();
    return t;
  }

  // 表示中の質問がすべて回答済みか
  function complete() {
    var radios = Array.prototype.filter.call(document.querySelectorAll('input[type=radio]'), visible);
    var names = {};
    radios.forEach(function (r) { names[r.name] = names[r.name] || r.checked; });
    for (var n in names) if (!names[n]) return false;

    var selects = Array.prototype.filter.call(document.querySelectorAll('select'), visible);
    for (var i = 0; i < selects.length; i++) if (!selects[i].value) return false;

    // 「注意事項に関して全て確認しました。」
    var notice = document.querySelector('input[type=checkbox][name=check]');
    if (notice && visible(notice) && !notice.checked) return false;

    // 開いている詳細欄（box-XX）は 1 つ以上選択が必要
    var boxes = Array.prototype.filter.call(document.querySelectorAll('tr[id^=box-]'), visible);
    for (var j = 0; j < boxes.length; j++) {
      var cbs = Array.prototype.filter.call(boxes[j].querySelectorAll('input[type=checkbox]'), visible);
      if (cbs.length && !cbs.some(function (c) { return c.checked; })) return false;
    }
    return true;
  }

  function nextButtons() {
    return Array.prototype.filter.call(document.querySelectorAll('a, button, input[type=submit]'), function (b) {
      return labelOf(b) === '次へ';
    });
  }
  function refresh() {
    var ok = complete();
    nextButtons().forEach(function (b) { b.classList.toggle('is-disabled', !ok); });
  }

  // --- 画面遷移（本番の JSF 送信 jsfcljs の代わり） ---
  var lastClicked = '';
  document.addEventListener('click', function (e) {
    var t = e.target.closest ? e.target.closest('a, button, input[type=submit], input[type=button]') : null;
    lastClicked = t ? labelOf(t) : '';
    if (t && t.classList.contains('is-disabled')) { e.preventDefault(); e.stopImmediatePropagation(); }
  }, true);

  window.jsfcljs = function () {
    if (lastClicked === '次へ' || lastClicked === '事前問診回答の開始') {
      if (lastClicked === '次へ' && !complete()) return false;
      location.href = window.MOCK_NEXT;
    } else if (lastClicked === '確認') {
      location.href = 'submitted.html';
    } else if (lastClicked === '戻る') {
      history.back();
    }
    return false;
  };

  // 「献血の同意」の「次へ」は Ajax 送信（A4J）
  window.A4J = { AJAX: { Submit: function () { return window.jsfcljs(); } } };

  document.addEventListener('change', function () { setTimeout(refresh, 0); }, true);
  document.addEventListener('click', function () { setTimeout(refresh, 0); });
  window.addEventListener('DOMContentLoaded', refresh);
  refresh();
})();
