import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { useAsync } from "../hooks/useAsync";

function AsyncHarness({ load }: { load: (signal: AbortSignal) => Promise<string> }) {
  const { data, error, isLoading, reload } = useAsync(load);
  return (
    <div>
      <p>data:{data ?? "none"}</p>
      <p>error:{error?.message ?? "none"}</p>
      <p>loading:{String(isLoading)}</p>
      <button type="button" onClick={reload}>
        Reload
      </button>
    </div>
  );
}

describe("useAsync loader transitions", () => {
  it("keeps usable data while a same-loader refresh is in flight and replaces it on success", async () => {
    let calls = 0;
    let resolveSecond: ((value: string) => void) | undefined;
    const load = (): Promise<string> => {
      calls += 1;
      if (calls === 1) {
        return Promise.resolve("first");
      }
      return new Promise<string>((resolve) => {
        resolveSecond = resolve;
      });
    };
    const user = userEvent.setup();
    render(<AsyncHarness load={load} />);
    expect(await screen.findByText("data:first")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Reload" }));

    expect(screen.getByText("data:first")).toBeInTheDocument();
    expect(screen.getByText("loading:true")).toBeInTheDocument();

    act(() => {
      resolveSecond?.("second");
    });

    expect(await screen.findByText("data:second")).toBeInTheDocument();
  });

  it("keeps usable data when a same-loader refresh fails", async () => {
    let calls = 0;
    let rejectSecond: ((reason?: unknown) => void) | undefined;
    const load = (): Promise<string> => {
      calls += 1;
      if (calls === 1) {
        return Promise.resolve("first");
      }
      return new Promise<string>((_resolve, reject) => {
        rejectSecond = reject;
      });
    };
    const user = userEvent.setup();
    render(<AsyncHarness load={load} />);
    expect(await screen.findByText("data:first")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Reload" }));
    act(() => {
      rejectSecond?.(new Error("boom"));
    });

    expect(
      await screen.findByText("error:Something went wrong. Please try again."),
    ).toBeInTheDocument();
    expect(screen.getByText("data:first")).toBeInTheDocument();
  });
});
