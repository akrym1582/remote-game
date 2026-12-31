const byId = id => document.getElementById(id);
const labels = {running:"稼働中", stopped:"停止中（割り当てあり）", deallocated:"割り当て解除済み",
  starting:"起動中", stopping:"停止中", deallocating:"割り当て解除中"};
let busy = false, until = 0;
async function update(action) {
  if (busy) return;
  busy = true;
  for (const id of ["start","stop","refresh"]) byId(id).disabled = true;
  try {
    const response = await fetch(action ? "/vm/" + action : "/vm", {
      method: action ? "POST" : "GET", redirect:"error", cache:"no-store",
      headers: action ? {"X-RG-Confirm":action} : {}
    });
    if (!response.ok) {
      const errors = {403:"ログイン状態と VM のアクセス権を確認してください。",429:"少し待ってから更新してください。",
        503:"VM 管理が未設定です。ゲーム画面は直接開けます。"};
      throw new Error(errors[response.status] || "Azure への接続を確認してください。");
    }
    if (action) {
      until = Date.now() + 15000;
      byId("state").textContent = "操作を受け付けました";
      byId("message").textContent = "完了まで数分かかる場合があります。";
      return;
    }
    const {state} = await response.json();
    byId("state").textContent = labels[state] || "状態不明";
    byId("message").textContent = state === "running" ? "配信ホストの準備ができたらゲーム画面に進めます。" : "状態は 15 秒ごとに更新されます。";
    byId("start").disabled = Date.now() < until || !["stopped","deallocated"].includes(state);
    byId("stop").disabled = Date.now() < until || !["running","stopped"].includes(state);
  } catch (e) {
    byId("state").textContent = "確認できません";
    byId("message").textContent = e instanceof TypeError ? "再ログインして状態を確認してください。" : e.message;
  } finally {
    busy = false;
    byId("refresh").disabled = false;
  }
}
byId("refresh").onclick = () => update();
byId("start").onclick = () => confirm("VM を起動すると利用料金が発生します。起動しますか？") && update("start");
byId("stop").onclick = () => confirm("配信とゲームを終了し、VM の割り当てを解除します。保存は済んでいますか？") && update("deallocate");
update();
setInterval(() => { if (!document.hidden) update(); }, 15000);
