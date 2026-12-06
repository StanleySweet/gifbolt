Feature: Decoding the next frame ahead of time

  Scenario: Frames decoded ahead are identical to synchronous decoding over a loop
    Given the large GIF and its synchronously decoded frames
    When every frame is requested ahead and taken, twice around the loop
    Then every taken frame equals its synchronous decode

  Scenario: Three loops reuse a fixed set of pixel buffers
    Given the large GIF and its synchronously decoded frames
    When every frame is requested ahead and taken, 3 times around the loop
    Then every taken frame equals its synchronous decode
    And the pixel buffers made stay at 3 or fewer and did not grow after the first loop

  Scenario: A ready frame is only handed out for the request it was decoded for
    Given the large GIF and its synchronously decoded frames
    When frame 1 is requested ahead and becomes ready
    Then asking for frame 2 gets nothing
    And asking for frame 1 at another display size gets nothing
    And asking for frame 1 gets the synchronous pixels

  Scenario: Invalidating discards the frame decoded ahead
    Given the large GIF and its synchronously decoded frames
    When frame 1 is requested ahead and becomes ready
    And the decoded-ahead frame is invalidated
    Then asking for frame 1 gets nothing

  Scenario: Disposing while the worker decodes is safe
    Given the large GIF and its synchronously decoded frames
    Then disposing right after a request never fails, 20 times

  Scenario: A playing controller shows the same pixels over two loops, resets included
    Given a controller with the large GIF and decode-ahead
    When the controller plays through two loops
    Then every shown frame equals its synchronous decode

  Scenario: Seeking and rewinding a playing controller show the right pixels
    Given a controller with the large GIF and decode-ahead
    When I play the controller
    And I show frame 0
    And I go to frame 7 and show it
    And I go to frame 3 and show it
    And I rewind the controller
    And I go to frame 0 and show it
    Then every shown frame equals its synchronous decode

  Scenario: Disposing a playing controller while it decodes ahead is safe
    Given a controller with the large GIF and decode-ahead
    When I play the controller
    And I show frame 0
    And I dispose the controller
    Then the controller state is "Disposed"
