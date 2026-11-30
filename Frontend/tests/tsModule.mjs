// Helper dùng chung cho các test nạp file .ts bằng data: URL.
// Module nạp từ data: URL không phân giải được import tương đối ('../auth/permissions'),
// nên test phải thay các import đó bằng bản giả trước khi transpile.

/** Thay đúng một đoạn; báo lỗi rõ ràng nếu mã nguồn đã đổi và không còn đoạn cần thay. */
export function replaceOnce(source, search, replacement, file) {
  if (!source.includes(search))
    throw new Error(`${file}: không tìm thấy đoạn cần thay:\n  ${search}\nMã nguồn đã đổi, hãy cập nhật test.`);
  return source.replace(search, replacement);
}

export const PERMISSIONS_IMPORT = "import { FORBIDDEN_MESSAGE, notifyAuthFailure } from '../auth/permissions';";

// Bản giả: ghi lại mã lỗi vào globalThis.__authFailures để test kiểm tra được (Node không có window).
export const PERMISSIONS_STUB =
  "const FORBIDDEN_MESSAGE = 'Bạn không có quyền thực hiện thao tác này.';" +
  ' const notifyAuthFailure = (status) => { (globalThis.__authFailures ??= []).push(status); };';
