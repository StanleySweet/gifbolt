Feature: Animation controller base

  Scenario: Play, pause and stop drive the animation context
    Given a controller with the sample GIF loaded
    When I play the controller
    Then the controller is playing
    When I pause the controller
    Then the controller is not playing
    When I play the controller
    And I stop the controller
    Then the controller is not playing

  Scenario: Repeat behavior is forwarded to the context
    Given a controller with the sample GIF loaded
    When I set the controller repeat behavior to "3x"
    Then the controller repeat count is 3

  Scenario: A blank repeat behavior is ignored
    Given a controller with the sample GIF loaded
    When I set the controller repeat behavior to " "
    Then the controller repeat count follows the GIF metadata

  Scenario: The base class records the scaling filter
    Given a controller with the sample GIF loaded
    When I set the controller scaling filter to Lanczos
    Then the scaling filter is Lanczos

  Scenario: A repeat behavior set before the context exists is applied on creation
    Given a controller with the sample GIF loaded but no context yet
    When I set the controller repeat behavior to "3x"
    And I create the controller context
    Then the controller repeat count is 3

  Scenario: Without a request the context loops forever
    Given a controller with the sample GIF loaded but no context yet
    When I create the controller context
    Then the controller repeat count is -1

  Scenario: A tick before the frame delay waits, after it advances
    Given a controller with the sample GIF loaded
    When I play the controller
    Then a tick yields "Wait"
    When I wait longer than the frame delay
    Then a tick yields "Frame"

  Scenario: Without a player nothing happens
    Given a controller without a player
    When I play the controller
    And I pause the controller
    And I stop the controller
    And I set the controller repeat behavior to "3x"
    Then the controller repeat count is 1

  Scenario: Dispose releases the context
    Given a controller with the sample GIF loaded
    When I dispose the controller
    And I play the controller
    Then the controller repeat count is 1

  Scenario: Hiding pauses a playing animation and showing resumes it
    Given a controller with the sample GIF loaded
    When I play the controller
    And I hide the controller
    Then the controller is not playing
    When I show the controller
    Then the controller is playing

  Scenario: Hiding a paused animation does not resume it when shown
    Given a controller with the sample GIF loaded
    When I hide the controller
    And I show the controller
    Then the controller is not playing

  Scenario: A new controller is loading and ignores playback calls
    Given a controller without a player
    Then the controller state is "Loading"
    When I play the controller
    Then the controller state is "Loading"
    And the controller raised Started 0 times

  Scenario: A loaded controller is ready, not playing
    Given a controller with the sample GIF loaded
    Then the controller state is "Ready"
    And the controller does not report complete

  Scenario: Play, pause and stop move through the states
    Given a controller with the sample GIF loaded
    When I play the controller
    Then the controller state is "Playing"
    When I pause the controller
    Then the controller state is "Paused"
    When I play the controller
    Then the controller state is "Playing"
    When I stop the controller
    Then the controller state is "Ready"

  Scenario: Pausing a controller that is not playing keeps it ready
    Given a controller with the sample GIF loaded
    When I pause the controller
    Then the controller state is "Ready"
    When I play the controller
    Then the controller raised Started 1 time

  Scenario: Started is raised once per fresh play, not when resuming
    Given a controller with the sample GIF loaded
    When I play the controller
    And I pause the controller
    And I play the controller
    Then the controller raised Started 1 time
    When I stop the controller
    And I play the controller
    Then the controller raised Started 2 times

  Scenario: Completing raises Completed once and a new play starts again
    Given a controller with the sample GIF loaded
    When I play the controller
    And the animation completes
    Then the controller state is "Completed"
    And the controller reports complete
    And the controller is not playing
    And the controller raised Completed 1 time
    When I play the controller
    Then the controller state is "Playing"
    And the controller does not report complete
    And the controller raised Started 2 times

  Scenario: Stopping a completed animation keeps it completed, rewinding clears it
    Given a controller with the sample GIF loaded
    When I play the controller
    And the animation completes
    And I stop the controller
    Then the controller reports complete
    When I rewind the controller
    Then the controller state is "Ready"
    And the controller does not report complete

  Scenario: Rewinding keeps a playing animation playing and starts it again
    Given a controller with the sample GIF loaded
    When I play the controller
    And I rewind the controller
    Then the controller state is "Playing"
    And the controller raised Started 2 times

  Scenario: Hiding suspends a playing animation and showing resumes it without a new Started
    Given a controller with the sample GIF loaded
    When I play the controller
    And I hide the controller
    Then the controller state is "Suspended"
    When I show the controller
    Then the controller state is "Playing"
    And the controller raised Started 1 time

  Scenario: Hiding a paused animation changes nothing
    Given a controller with the sample GIF loaded
    When I play the controller
    And I pause the controller
    And I hide the controller
    Then the controller state is "Paused"

  Scenario: Pausing a suspended animation is the caller's choice and showing does not resume it
    Given a controller with the sample GIF loaded
    When I play the controller
    And I hide the controller
    And I pause the controller
    And I show the controller
    Then the controller state is "Paused"

  Scenario: Repeated visibility checks while out of view keep one suspension
    Given a controller with the sample GIF loaded
    When I play the controller
    And I hide the controller
    And I hide the controller
    Then the controller state is "Suspended"
    When I show the controller
    And I show the controller
    Then the controller state is "Playing"
    And the controller raised Started 1 time

  Scenario: Stopping a suspended animation is the caller's choice and showing does not resume it
    Given a controller with the sample GIF loaded
    When I play the controller
    And I hide the controller
    And I stop the controller
    And I show the controller
    Then the controller state is "Ready"

  Scenario: Disposed is final
    Given a controller with the sample GIF loaded
    When I play the controller
    And I dispose the controller
    And I play the controller
    Then the controller state is "Disposed"
    And the controller raised Completed 0 times

  Scenario: A load that finishes becomes ready and calls back
    Given a controller loading the sample GIF with the worker held back
    Then the controller state is "Loading"
    When the worker finishes loading
    And the UI thread runs the posted work
    Then the controller state is "Ready"
    And the load callback ran 1 time

  Scenario: A load that finishes after dispose is dropped
    Given a controller loading the sample GIF with the worker held back
    When I dispose the controller
    And the worker finishes loading
    And the UI thread runs the posted work
    Then the controller state is "Disposed"
    And the load callback ran 0 times
