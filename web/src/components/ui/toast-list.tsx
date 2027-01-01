import { useToasts } from "@/hooks/use-toast"
import {
  Toast,
  ToastClose,
  ToastDescription,
  ToastProvider,
  ToastTitle,
  ToastViewport,
} from "@/components/ui/toast"

// 渲染层只依赖通知和翻译好的文案，可在独立工具中复用。
interface ToastListProps {
  closeLabel: string
  regionLabel?: string
  viewportLabel?: string
}

export function ToastList({ closeLabel, regionLabel, viewportLabel }: ToastListProps) {
  const toasts = useToasts()

  return (
    <ToastProvider label={regionLabel}>
      {toasts.map(function ({ id, title, description, action, ...props }) {
        return (
          <Toast key={id} {...props}>
            <div className="grid min-w-0 gap-1 [overflow-wrap:anywhere]">
              {title && <ToastTitle>{title}</ToastTitle>}
              {description && (
                <ToastDescription>{description}</ToastDescription>
              )}
            </div>
            {action}
            <ToastClose aria-label={closeLabel} />
          </Toast>
        )
      })}
      <ToastViewport label={viewportLabel} />
    </ToastProvider>
  )
}
