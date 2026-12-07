"use strict";

const get = (id) => document.getElementById(id);
const ui = Object.fromEntries([
  "converter-form", "file-input", "dropzone", "drop-icon", "file-title", "file-caption",
  "file-error", "directory", "pick-folder", "convert", "convert-label",
  "job", "job-symbol", "job-icon", "job-message", "job-detail",
  "progress-label", "progress", "open-folder", "job-errors", "job-error-count", "job-error-list",
  "cache-browser", "cache-count", "cache-dir", "cache-pick", "cache-refresh", "cache-status", "cache-list", "cache-use",
  "mobile-settings", "settings", "close-settings", "settings-folder", "settings-folder-pick",
  "settings-folder-reset", "settings-version", "settings-message",
].map((id) => [id, get(id)]));

const maxFileSize = 1024 ** 3;
const android = window.AudioConverterAndroid;
let source = null;
let ready = false;
let busy = false;
let choosing = false;
let lastOutput = null;
let receiveFolder = null;
const cacheSelection = new Set();

function syncControls() {
  ui.convert.disabled = !ready || !source || busy || choosing;
  ui["file-input"].disabled = busy;
  ui.dropzone.disabled = busy;
  ui.directory.disabled = busy;
  ui["pick-folder"].disabled = !ready || busy || choosing;
  ui["cache-pick"].disabled = busy;
  ui["cache-refresh"].disabled = busy;
  ui["cache-use"].disabled = busy || !cacheSelection.size;
  ui["cache-use"].textContent = cacheSelection.size ? `使用 ${cacheSelection.size} 个文件` : "使用所选";
  ui["settings-folder-pick"].disabled = busy || choosing;
  ui["settings-folder-reset"].disabled = busy || choosing;
  ui["convert-label"].textContent = busy ? "转换中…" : source?.count > 1
    ? `批量转换 ${source.count} 个文件` : "转换为 MP3";
}

function showFileError(message = "") {
  ui["file-error"].textContent = message;
  ui["file-error"].hidden = !message;
}

function fileSize(bytes) {
  const units = ["B", "KB", "MB", "GB"];
  const index = bytes > 0 ? Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024))) : 0;
  return new Intl.NumberFormat("zh-CN", {maximumFractionDigits: 1}).format(bytes / 1024 ** index) + " " + units[index];
}

function selectFiles(files) {
  if (busy || !files.length) return;
  if (files.length !== 1) {
    showFileError("每次转换一个文件，请拖入一首歌。");
    return;
  }
  const [file] = files;
  if (!/\.(ncm|uc)$/i.test(file.name)) {
    showFileError("请选择扩展名为 .ncm 或 .uc 的文件。");
    return;
  }
  if (file.size !== null && (!file.size || file.size > maxFileSize)) {
    showFileError("文件为空或超过 1 GB，请选择一个有效的音频文件。");
    return;
  }
  source = file;
  lastOutput = null;
  ui.job.hidden = true;
  showFileError();
  ui.dropzone.classList.add("has-file");
  ui["drop-icon"].setAttribute("href", "#icon-file");
  const batch = file.count > 1;
  ui["file-title"].textContent = batch ? `已选择 ${file.count} 个文件` : file.name;
  const swap = document.createElement("span");
  swap.textContent = "更换文件";
  ui["file-caption"].replaceChildren(batch || file.size === null ? "" : fileSize(file.size), swap);
  if (file.skipped) showFileError(`已跳过 ${file.skipped} 个无法读取或不支持的文件。`);
  syncControls();
}

function showJob(state, percent, message, detail = "", errors = []) {
  const working = state === "working";
  const done = state === "done";
  ui.job.hidden = false;
  ui.job.dataset.state = state;
  if (ui["job-message"].textContent !== message) ui["job-message"].textContent = message;
  ui["job-detail"].textContent = detail;
  ui["job-detail"].hidden = !detail;
  ui["job-symbol"].hidden = working;
  ui["job-icon"].setAttribute("href", done ? "#icon-check" : "#icon-alert");
  ui.progress.hidden = !working;
  ui.progress.value = percent;
  ui["progress-label"].hidden = !working;
  ui["progress-label"].textContent = percent + "%";
  ui["open-folder"].hidden = !done;
  if (android && done) ui["open-folder"].lastChild.textContent = lastOutput?.count > 1 ? "打开最后一个文件" : "打开文件";
  if (!working || !ui["job-errors"].hidden) {
    ui["job-errors"].hidden = !errors.length;
    ui["job-errors"].open = false;
    ui["job-error-count"].textContent = `${errors.length} 个文件转换失败`;
    ui["job-error-list"].replaceChildren(...errors.map((message) => {
      const item = document.createElement("li");
      item.textContent = message;
      return item;
    }));
  }
}

function nativePayload(text) {
  const payload = JSON.parse(text);
  if (payload.error) throw new Error(payload.error);
  return payload;
}

async function api(path, data) {
  if (android) {
    if (path === "/api/config") return nativePayload(android.config());
    if (path === "/api/folder") {
      return new Promise((resolve, reject) => {
        receiveFolder = (folder) => {
          if (folder.error) reject(new Error(folder.error));
          else resolve(folder);
        };
        android.chooseFolder();
      });
    }
    if (path === "/api/open-folder") return nativePayload(android.openResult());
    return nativePayload(android.job(path.split("/").pop()));
  }
  const options = data === undefined ? {} : {
    method: "POST",
    headers: {"Content-Type": "application/json", "X-Audio-Converter": "1"},
    body: JSON.stringify(data),
  };
  const response = await fetch(path, options);
  const payload = await response.json();
  if (!response.ok) throw new Error(payload.error || "请求失败，请重试。");
  return payload;
}

function startUpload(file, directory) {
  if (android) return Promise.resolve(nativePayload(android.start(file.token)).id);
  return new Promise((resolve, reject) => {
    const params = new URLSearchParams({name: file.name, directory});
    const xhr = new XMLHttpRequest();
    xhr.open("POST", "/api/jobs?" + params);
    xhr.responseType = "json";
    xhr.setRequestHeader("X-Audio-Converter", "1");
    xhr.setRequestHeader("Content-Type", "application/octet-stream");
    xhr.upload.addEventListener("progress", (event) => {
      if (event.lengthComputable) {
        const percent = Math.min(10, Math.floor(event.loaded / event.total * 10));
        showJob("working", percent, "正在读取文件…");
      }
    });
    xhr.addEventListener("load", () => {
      if (xhr.status === 202 && xhr.response?.id) resolve(xhr.response.id);
      else reject(new Error(xhr.response?.error || "文件读取失败，请重试。"));
    });
    xhr.addEventListener("error", () => reject(new Error("与本机转换服务的连接已中断。")));
    xhr.send(file);
  });
}

const pause = (ms) => new Promise((resolve) => window.setTimeout(resolve, ms));

async function watchJob(id) {
  let missed = 0;
  while (true) {
    let job;
    try {
      job = await api("/api/jobs/" + id);
      missed = 0;
    } catch (error) {
      if (++missed >= 3) throw error;
      await pause(300);
      continue;
    }
    if (job.state === "failed") {
      if (job.count > 1) showJob("failed", 100, job.message, "", job.errors);
      else throw new Error(job.message);
      return;
    }
    if (job.state === "done") {
      lastOutput = job;
      if (job.count > 1) showJob("done", 100, job.message, "", job.errors);
      else showJob("done", 100, "转换完成", job.filename + " · " + fileSize(job.size));
      return;
    }
    showJob("working", job.percent, job.message);
    await pause(180);
  }
}

ui.dropzone.addEventListener("click", () => {
  if (android) {
    android.chooseFile();
    return;
  }
  ui["file-input"].value = "";
  ui["file-input"].click();
});
ui["file-input"].addEventListener("change", () => selectFiles(ui["file-input"].files));

for (const name of ["dragover", "drop"]) {
  document.addEventListener(name, (event) => {
    if (event.dataTransfer?.types.includes("Files")) event.preventDefault();
  });
}
ui.dropzone.addEventListener("dragover", (event) => {
  if (!event.dataTransfer?.types.includes("Files")) return;
  event.preventDefault();
  event.dataTransfer.dropEffect = busy ? "none" : "copy";
  if (!busy) ui.dropzone.dataset.drag = "true";
});
ui.dropzone.addEventListener("dragleave", (event) => {
  if (!ui.dropzone.contains(event.relatedTarget)) delete ui.dropzone.dataset.drag;
});
ui.dropzone.addEventListener("drop", (event) => {
  event.preventDefault();
  delete ui.dropzone.dataset.drag;
  if (event.dataTransfer) selectFiles(event.dataTransfer.files);
});

ui["pick-folder"].addEventListener("click", async () => {
  choosing = true;
  const label = ui["pick-folder"].querySelector("span");
  label.textContent = "选择中…";
  syncControls();
  try {
    const {directory} = await api("/api/folder", {directory: ui.directory.value});
    if (directory) {
      ui.directory.value = directory;
      if (ui.job.dataset.state === "failed") ui.job.hidden = true;
    }
  } catch (error) {
    showJob("failed", 0, error.message);
  } finally {
    choosing = false;
    label.textContent = "选目录";
    syncControls();
  }
});

ui["converter-form"].addEventListener("submit", async (event) => {
  event.preventDefault();
  if (!ready || busy || choosing || !source) return;
  const directory = ui.directory.value.trim();
  if (!directory) {
    ui.directory.focus();
    return;
  }
  busy = true;
  lastOutput = null;
  showFileError();
  syncControls();
  showJob("working", 0, "正在读取文件…");
  try {
    const id = await startUpload(source, directory);
    await watchJob(id);
  } catch (error) {
    showJob("failed", 0, error.message);
  } finally {
    busy = false;
    syncControls();
  }
});

ui["open-folder"].addEventListener("click", async () => {
  if (!lastOutput) return;
  ui["open-folder"].disabled = true;
  try {
    await api("/api/open-folder", {directory: lastOutput.directory});
  } catch (error) {
    showJob("done", 100, lastOutput.message || "转换完成", error.message, lastOutput.errors || []);
  } finally {
    ui["open-folder"].disabled = false;
  }
});

async function initialize() {
  syncControls();
  try {
    const config = await api("/api/config");
    if (!ui.directory.value) ui.directory.value = config.directory;
    if (config.version) ui["settings-version"].textContent = `版本 ${config.version}`;
    ready = config.ready;
    if (!ready) showJob("failed", 0, "找不到 ncmdump 或 FFmpeg，请检查它们是否已安装。");
  } catch {
    showJob("failed", 0, "无法启动转换。请重新打开音轨转换。");
  }
  syncControls();
}

if (android) {
  ui.directory.readOnly = true;
  ui["open-folder"].lastChild.textContent = "打开文件";
  ui["file-caption"].firstChild.textContent = "可多选，或 ";
  ui["mobile-settings"].hidden = false;
  ui["mobile-settings"].addEventListener("click", () => {
    ui["settings-folder"].textContent = ui.directory.value;
    ui["settings-message"].hidden = true;
    ui.settings.showModal();
  });
  ui["close-settings"].addEventListener("click", () => ui.settings.close());
  ui["settings-folder-pick"].addEventListener("click", () => {
    ui.settings.close();
    ui["pick-folder"].click();
  });
  ui["settings-folder-reset"].addEventListener("click", () => {
    const message = ui["settings-message"];
    try {
      const {directory} = nativePayload(android.resetOutputFolder());
      ui.directory.value = directory;
      ui["settings-folder"].textContent = directory;
      message.textContent = "已恢复默认保存目录。";
    } catch (error) {
      message.textContent = error.message;
    }
    message.hidden = false;
  });
  window.onAndroidAudioFile = (document) => {
    if (document.error) showFileError(document.error);
    else {
      selectFiles([document]);
      if (source === document) {
        ui["cache-browser"].open = false;
        cacheSelection.clear();
        ui["cache-list"].querySelectorAll("input:checked").forEach((input) => { input.checked = false; });
        syncControls();
      }
    }
  };
  window.onAndroidAudioFolder = (folder) => {
    if (receiveFolder) receiveFolder(folder);
    receiveFolder = null;
  };
  window.onAndroidAudioDrag = (over) => {
    if (over && !busy) ui.dropzone.dataset.drag = "true";
    else delete ui.dropzone.dataset.drag;
  };
  ui["cache-browser"].hidden = false;
  ui["cache-pick"].addEventListener("click", () => android.browseCache());
  ui["cache-refresh"].addEventListener("click", () => android.scanCache(true));
  ui["cache-use"].addEventListener("click", () => android.chooseCachedFiles(JSON.stringify(Array.from(cacheSelection))));
  const cacheRows = [];
  let cacheCount = 0;
  window.onAndroidAudioCache = (update) => {
    const status = ui["cache-status"];
    const list = ui["cache-list"];
    switch (update.phase) {
      case "start":
        ui["cache-count"].textContent = "";
        ui["cache-dir"].hidden = true;
        cacheRows.length = 0;
        cacheSelection.clear();
        syncControls();
        list.replaceChildren();
        status.textContent = "正在查找缓存…";
        break;
      case "files":
        cacheCount = update.count;
        ui["cache-count"].textContent = `${cacheCount} 个文件`;
        ui["cache-dir"].textContent = update.directory;
        ui["cache-dir"].hidden = !update.directory;
        status.textContent = cacheCount ? "正在检查缓存完整性…" : update.directory
          ? "这个文件夹里没有 .uc 或 .ncm 文件。" : update.privateStorage
            ? "Android 限制访问网易云私有目录。请选择存有缓存文件的文件夹。"
            : "未找到可读缓存，刷新以搜索手机目录，或选择文件夹。";
        break;
      case "rows": {
        const fragment = document.createDocumentFragment();
        for (const entry of update.entries) {
          const row = document.createElement("li");
          const button = document.createElement("button");
          const title = document.createElement("strong");
          const name = document.createElement("small");
          const state = document.createElement("small");
          const control = document.createElement("label");
          const checkbox = document.createElement("input");
          button.type = "button";
          title.textContent = entry.title;
          name.textContent = entry.name;
          state.textContent = "待检查";
          state.className = "cache-state";
          button.append(title, name, state);
          button.addEventListener("click", () => { if (!busy) android.chooseCached(entry.id); });
          control.className = "cache-select";
          checkbox.type = "checkbox";
          checkbox.setAttribute("aria-label", "选择 " + entry.title);
          checkbox.addEventListener("change", () => {
            if (busy) { checkbox.checked = cacheSelection.has(entry.id); return; }
            if (checkbox.checked) cacheSelection.add(entry.id);
            else cacheSelection.delete(entry.id);
            syncControls();
          });
          control.append(checkbox);
          row.append(button, control);
          fragment.append(row);
          cacheRows[entry.id] = state;
        }
        list.append(fragment);
        break;
      }
      case "checks":
        update.entries.forEach((result, index) => {
          const row = cacheRows[update.first + index];
          if (row) row.textContent = result;
        });
        status.textContent = `已检查 ${update.checked} / ${cacheCount} 个文件`;
        break;
      case "message":
        status.textContent = update.text;
        break;
    }
  };
  android.startCache();
}

initialize();
