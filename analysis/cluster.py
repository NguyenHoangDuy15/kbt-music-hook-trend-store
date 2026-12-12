"""Bước 8: gom các câu hook giống nhau thành cụm.

Chạy:  uv run --project analysis python analysis/cluster.py < input.json > output.json
Worker (.NET) gọi script này qua stdin/stdout. Script KHÔNG kết nối DB, KHÔNG cần key:
nó chỉ nhận chữ, trả số. .NET lo đọc/ghi Postgres.

Vào (stdin, JSON):
  {"items": [{"id": "<video_id>", "text": "<câu hook | khuôn câu>"}, ...],
   "model": "BAAI/bge-small-en-v1.5", "min_cluster_size": 3, "seed": 42}
Ra (stdout, JSON):
  {"model": ..., "dim": 384,
   "points": [{"id", "embedding": [384 số], "x", "y", "cluster"}],   cluster = -1 là "nhiễu" (không thuộc cụm nào)
   "clusters": [{"cluster", "size", "medoid"}]}                          medoid = video có câu hook "điển hình" nhất cụm

Các bước:
  1. Nhúng (embedding): mỗi câu → vector 384 số bằng model bge-small chạy trên máy (miễn phí, ~70 MB, tải lần đầu).
     Hai câu nghĩa gần nhau → hai vector gần nhau (cosine).
  2. UMAP: nén 384 chiều → 2 chiều để VẼ bản đồ, và → vài chiều để GOM CỤM (gom trên 384 chiều kém vì "lời nguyền số chiều").
  3. HDBSCAN: tự tìm số cụm (không phải đoán trước k như k-means), điểm lạc loài để là nhiễu (-1).
"""

from __future__ import annotations

import json
import os
import sys
import warnings
from pathlib import Path

import numpy as np

warnings.filterwarnings("ignore")   # cảnh báo của thư viện không ảnh hưởng kết quả; giữ stderr gọn cho log Worker
os.environ.setdefault("HF_HUB_DISABLE_PROGRESS_BARS", "1")


def log(msg: str) -> None:
    # stdout dành riêng cho JSON kết quả → mọi lời nhắn in ra stderr (Worker ghi vào log)
    print(msg, file=sys.stderr, flush=True)


def embed(texts: list[str], model: str) -> np.ndarray:
    """Câu → vector 384 số (đã chuẩn hóa). Model tải lần đầu vào TRENDHUB_EMBED_CACHE (server: volume /models)."""
    from fastembed import TextEmbedding

    cache = os.environ.get("TRENDHUB_EMBED_CACHE") or str(Path.home() / ".cache" / "trendhub" / "fastembed")
    encoder = TextEmbedding(model_name=model, cache_dir=cache)
    vectors = np.array(list(encoder.embed(texts)), dtype=np.float32)
    # Chuẩn hóa độ dài = 1 → khoảng cách Euclid tương đương cosine
    norms = np.linalg.norm(vectors, axis=1, keepdims=True)
    return vectors / np.clip(norms, 1e-12, None)


def reduce(vectors: np.ndarray, dims: int, seed: int) -> np.ndarray:
    """Giảm 384 chiều xuống `dims` chiều (2 = để vẽ; nhiều hơn = để gom cụm) bằng UMAP, giữ hàng xóm gần nhau."""
    n = len(vectors)
    if n < 6:
        # Quá ít điểm cho UMAP → chiếu PCA (đủ để vẽ)
        from sklearn.decomposition import PCA

        k = min(dims, n, vectors.shape[1])
        out = PCA(n_components=k, random_state=seed).fit_transform(vectors) if n > 1 else np.zeros((n, k))
        if out.shape[1] < dims:
            out = np.pad(out, ((0, 0), (0, dims - out.shape[1])))
        return out
    import umap

    reducer = umap.UMAP(
        n_components=dims,
        n_neighbors=max(2, min(15, n - 1)),   # ít video → ít hàng xóm
        min_dist=0.0 if dims > 2 else 0.1,    # gom cụm: điểm sát nhau; vẽ: thưa ra cho dễ nhìn
        metric="cosine",
        random_state=seed,                    # cố định → chạy lại ra cùng bản đồ
        init="random" if n < 20 else "spectral",
        n_jobs=1,
        compatibility_layout=True,            # giữ thuật toán cũ, ổn định giữa các phiên bản umap
    )
    return reducer.fit_transform(vectors)


def cluster(points: np.ndarray, min_size: int) -> np.ndarray:
    """Gán số cụm cho từng điểm (-1 = nhiễu). Cụm phải có ít nhất min_size câu."""
    from sklearn.cluster import HDBSCAN

    if len(points) < min_size:
        return np.full(len(points), -1)
    return HDBSCAN(min_cluster_size=min_size, min_samples=max(1, min_size - 1)).fit_predict(points)


def medoid(ids: list[str], vectors: np.ndarray) -> str:
    """Điểm gần tâm cụm nhất (theo cosine trên vector gốc) = câu hook tiêu biểu."""
    center = vectors.mean(axis=0)
    return ids[int(np.argmax(vectors @ center))]


def main() -> None:
    """Đọc yêu cầu từ stdin → nhúng → UMAP 2D (vẽ) + UMAP nhiều chiều (gom) → HDBSCAN → in JSON ra stdout."""
    req = json.load(sys.stdin)
    items = [i for i in req.get("items", []) if (i.get("text") or "").strip()]
    model = req.get("model") or "BAAI/bge-small-en-v1.5"
    min_size = int(req.get("min_cluster_size") or 3)
    seed = int(req.get("seed") or 42)
    if not items:
        json.dump({"model": model, "dim": 0, "points": [], "clusters": []}, sys.stdout)
        return

    ids = [i["id"] for i in items]
    log(f"Nhúng {len(ids)} câu hook bằng {model}…")
    vectors = embed([i["text"] for i in items], model)

    xy = reduce(vectors, 2, seed)
    space = reduce(vectors, min(10, max(2, len(ids) - 2)), seed) if len(ids) >= 6 else vectors
    labels = cluster(space, min_size)

    clusters = []
    for c in sorted(set(int(x) for x in labels) - {-1}):
        idx = np.where(labels == c)[0]
        clusters.append({"cluster": c, "size": int(len(idx)), "medoid": medoid([ids[i] for i in idx], vectors[idx])})
    log(f"Được {len(clusters)} cụm, {int((labels == -1).sum())} câu lạc loài.")

    json.dump({
        "model": model,
        "dim": int(vectors.shape[1]),
        "points": [
            {"id": ids[i], "embedding": [round(float(v), 6) for v in vectors[i]],
             "x": round(float(xy[i][0]), 4), "y": round(float(xy[i][1]), 4), "cluster": int(labels[i])}
            for i in range(len(ids))
        ],
        "clusters": clusters,
    }, sys.stdout)


if __name__ == "__main__":
    main()
