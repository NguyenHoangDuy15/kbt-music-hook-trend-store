import {
  type ColumnDef,
  flexRender,
  getCoreRowModel,
  getSortedRowModel,
  type SortingState,
  useReactTable,
} from '@tanstack/react-table'
import { ArrowDown, ArrowUp, ChevronLeft, ChevronRight } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { fmtInt } from '@/lib/format'
import { cn } from '@/lib/utils'

type Paging = {
  page: number
  pageSize: number
  total: number
  onPageChange: (page: number) => void
}

type Props<T> = {
  columns: ColumnDef<T, any>[]
  data: T[]
  /** Có paging = phân trang Ở SERVER (bảng chỉ giữ 1 trang). Không có = toàn bộ dữ liệu, sắp xếp tại trình duyệt. */
  paging?: Paging
  rowClassName?: (row: T) => string | undefined
  getRowId?: (row: T) => string
  /** Đang tải trang mới (vẫn hiện trang cũ, làm mờ). */
  fetching?: boolean
}

/**
 * Bảng dùng chung: TanStack Table lo logic (cột, sắp xếp), shadcn Table lo giao diện.
 * Bấm tiêu đề cột để sắp xếp (chỉ với bảng không phân trang server).
 */
export function DataTable<T>({ columns, data, paging, rowClassName, getRowId, fetching }: Props<T>) {
  const [sorting, setSorting] = useState<SortingState>([])
  const table = useReactTable({
    data,
    columns,
    getRowId,
    state: { sorting },
    onSortingChange: setSorting,
    getCoreRowModel: getCoreRowModel(),
    getSortedRowModel: paging ? undefined : getSortedRowModel(),
    manualSorting: !!paging,
    enableSorting: !paging,
  })

  const pages = paging ? Math.max(1, Math.ceil(paging.total / paging.pageSize)) : 1

  return (
    <div className={cn('space-y-3 transition-opacity', fetching && 'opacity-60')}>
      <div className="overflow-x-auto rounded-lg border">
        <Table>
          <TableHeader>
            {table.getHeaderGroups().map((hg) => (
              <TableRow key={hg.id}>
                {hg.headers.map((h) => {
                  const sorted = h.column.getIsSorted()
                  return (
                    <TableHead
                      key={h.id}
                      className={cn(h.column.getCanSort() && 'cursor-pointer select-none', (h.column.columnDef.meta as Meta)?.className)}
                      onClick={h.column.getToggleSortingHandler()}
                      aria-sort={sorted === 'asc' ? 'ascending' : sorted === 'desc' ? 'descending' : undefined}
                    >
                      <span className="inline-flex items-center gap-1">
                        {flexRender(h.column.columnDef.header, h.getContext())}
                        {sorted === 'asc' && <ArrowUp className="size-3" />}
                        {sorted === 'desc' && <ArrowDown className="size-3" />}
                      </span>
                    </TableHead>
                  )
                })}
              </TableRow>
            ))}
          </TableHeader>
          <TableBody>
            {table.getRowModel().rows.length === 0 ? (
              <TableRow>
                <TableCell colSpan={columns.length} className="h-24 text-center text-muted-foreground">
                  Không có dòng nào
                </TableCell>
              </TableRow>
            ) : (
              table.getRowModel().rows.map((row) => (
                <TableRow key={row.id} className={rowClassName?.(row.original)}>
                  {row.getVisibleCells().map((cell) => (
                    <TableCell key={cell.id} className={(cell.column.columnDef.meta as Meta)?.className}>
                      {flexRender(cell.column.columnDef.cell, cell.getContext())}
                    </TableCell>
                  ))}
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </div>

      {paging && (
        <div className="flex items-center justify-between text-sm text-muted-foreground">
          <span>
            {fmtInt(paging.total)} dòng · trang {paging.page}/{pages}
          </span>
          <div className="flex gap-2">
            <Button variant="outline" size="sm" disabled={paging.page <= 1} onClick={() => paging.onPageChange(paging.page - 1)}>
              <ChevronLeft /> Trước
            </Button>
            <Button variant="outline" size="sm" disabled={paging.page >= pages} onClick={() => paging.onPageChange(paging.page + 1)}>
              Sau <ChevronRight />
            </Button>
          </div>
        </div>
      )}
    </div>
  )
}

/** meta.className trên cột: căn phải cột số, ẩn cột trên màn hình nhỏ... */
type Meta = { className?: string } | undefined
